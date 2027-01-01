using System.Net;
using LLM_Pilot.Core.Network;
using LLM_Pilot.Core.Ollama;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>Start/stop decisions against a simulated process list; no real Ollama process is touched.</summary>
public class OllamaServerControlTests
{
    private const string Endpoint = "http://127.0.0.1:11434";
    private const string AppPath = @"C:\Ollama\ollama app.exe";
    private const string ServerPath = @"C:\Ollama\ollama.exe";

    private sealed class FakeHost : IOllamaServerHost
    {
        public readonly Dictionary<int, OllamaProcessInfo> Processes = new();
        public readonly Dictionary<int, int> Listeners = new(); // port -> pid
        public readonly HashSet<string> Installed = new() { AppPath, ServerPath };
        public readonly List<OllamaLaunch> Launches = new();
        public readonly List<int> Killed = new();
        public bool Responding = true;
        public Action<FakeHost>? AfterKill;

        public string? OllamaHostVariable { get; set; }
        public int? FindListener(IPAddress address, int port) => Listeners.TryGetValue(port, out var id) ? id : null;
        public OllamaProcessInfo? GetProcess(int id) => Processes.GetValueOrDefault(id);
        public IReadOnlyList<int> FindProcesses(string name) => Processes.Values.Where(p => p.Name == name).Select(p => p.Id).ToList();
        public string? FindExecutable(string fileName) => Installed.FirstOrDefault(p => p.EndsWith("\\" + fileName));
        public bool FileExists(string path) => Installed.Contains(path);

        public void Start(OllamaLaunch launch)
        {
            Launches.Add(launch);
            Listeners[launch.Host is null ? 11434 : IPEndPoint.Parse(launch.Host).Port] = 900;
        }

        public void KillTree(int id)
        {
            Killed.Add(id);
            foreach (var gone in Processes.Values.Where(p => p.Id == id || p.ParentId == id).Select(p => p.Id).ToList())
            {
                Processes.Remove(gone);
                foreach (var port in Listeners.Where(l => l.Value == gone).Select(l => l.Key).ToList()) Listeners.Remove(port);
            }
            AfterKill?.Invoke(this);
        }

        public Task<bool> IsRespondingAsync(string endpoint, CancellationToken ct) =>
            Task.FromResult(Responding && Listeners.ContainsKey(new Uri(endpoint).Port));

        public void Run(int id, string name, int parent = 0, int? port = null)
        {
            Processes[id] = new(id, name, name == "ollama app" ? AppPath : ServerPath, parent);
            if (port is int p) Listeners[p] = id;
        }
    }

    private static OllamaServerControl Control(FakeHost host) => new(host)
    {
        StartTimeout = TimeSpan.FromMilliseconds(30),
        StopTimeout = TimeSpan.FromMilliseconds(30),
        RestartWatch = TimeSpan.FromMilliseconds(30),
        PollInterval = TimeSpan.FromMilliseconds(5),
    };

    [Theory]
    [InlineData("http://localhost:11434", true)]
    [InlineData("127.0.0.1:11434", true)]
    [InlineData("http://[::1]:11434", true)]
    [InlineData("http://192.168.1.20:11434", false)]
    [InlineData("https://localhost:11434", false)]
    [InlineData("", false)]
    public void Only_plain_loopback_endpoints_are_controllable(string endpoint, bool expected)
        => Assert.Equal(expected, OllamaServerControl.IsLocal(endpoint));

    [Theory]
    [InlineData(null, 11434)]
    [InlineData("0.0.0.0", 11434)]
    [InlineData("0.0.0.0:11500", 11500)]
    [InlineData(":11500", 11500)]
    [InlineData("http://127.0.0.1:11500/", 11500)]
    [InlineData("http://example", 80)]
    [InlineData("[::1]:11500", 11500)]
    [InlineData("::1", 11434)]
    public void Port_follows_OLLAMA_HOST(string? value, int expected)
        => Assert.Equal(expected, OllamaServerControl.ConfiguredPort(value));

    [Fact]
    public async Task Stop_ends_the_supervising_app_and_leaves_a_parallel_instance_alone()
    {
        var host = new FakeHost();
        host.Run(10, "ollama app");
        host.Run(11, "ollama", parent: 10, port: 11434);
        host.Run(20, "ollama", port: 11500);

        var result = await Control(host).StopAsync(Endpoint);

        Assert.Equal(OllamaServerOutcome.Stopped, result.Outcome);
        Assert.Equal(new[] { 10 }, host.Killed);
        Assert.Equal(20, host.Listeners[11500]);
    }

    [Fact]
    public async Task Stop_of_a_parallel_instance_leaves_the_app_and_its_server_alone()
    {
        var host = new FakeHost();
        host.Run(10, "ollama app");
        host.Run(11, "ollama", parent: 10, port: 11434);
        host.Run(20, "ollama", port: 11500);

        var result = await Control(host).StopAsync("http://localhost:11500");

        Assert.Equal(OllamaServerOutcome.Stopped, result.Outcome);
        Assert.Equal(new[] { 20 }, host.Killed);
        Assert.Equal(11, host.Listeners[11434]);
    }

    [Fact]
    public async Task Stop_never_ends_a_foreign_process_on_the_port()
    {
        var host = new FakeHost();
        host.Run(30, "com.docker.backend", port: 11434);

        var result = await Control(host).StopAsync(Endpoint);

        Assert.Equal(OllamaServerOutcome.PortOwnedByOther, result.Outcome);
        Assert.Contains("com.docker.backend", result.Detail);
        Assert.Empty(host.Killed);
    }

    [Fact]
    public async Task Stop_reports_a_server_that_comes_back()
    {
        var host = new FakeHost { AfterKill = h => h.Run(12, "ollama", port: 11434) };
        host.Run(11, "ollama", port: 11434);

        Assert.Equal(OllamaServerOutcome.RestartedByOther, (await Control(host).StopAsync(Endpoint)).Outcome);
    }

    [Fact]
    public async Task Stop_without_a_server_and_remote_endpoints_change_nothing()
    {
        var host = new FakeHost();
        Assert.Equal(OllamaServerOutcome.NotRunning, (await Control(host).StopAsync(Endpoint)).Outcome);
        Assert.Equal(OllamaServerOutcome.NotLocal, (await Control(host).StopAsync("http://10.0.0.5:11434")).Outcome);
        Assert.Equal(OllamaServerOutcome.NotLocal, (await Control(host).StartAsync("http://10.0.0.5:11434")).Outcome);
        Assert.Empty(host.Killed);
        Assert.Empty(host.Launches);
    }

    [Fact]
    public async Task Start_uses_the_app_hidden_on_the_configured_port()
    {
        var host = new FakeHost { OllamaHostVariable = "0.0.0.0" };

        Assert.Equal(OllamaServerOutcome.Started, (await Control(host).StartAsync(Endpoint)).Outcome);
        Assert.Equal(new OllamaLaunch(AppPath, "hidden", null), Assert.Single(host.Launches));
    }

    [Fact]
    public async Task Start_on_another_port_never_launches_the_app()
    {
        // The app would use its own port and, on a conflict, kill the instance already running there.
        var host = new FakeHost();
        host.Run(11, "ollama", port: 11434);

        Assert.Equal(OllamaServerOutcome.Started, (await Control(host).StartAsync("http://localhost:11500")).Outcome);
        Assert.Equal(new OllamaLaunch(ServerPath, "serve", "127.0.0.1:11500"), Assert.Single(host.Launches));
    }

    [Fact]
    public async Task Start_after_stop_restores_a_standalone_server()
    {
        var host = new FakeHost();
        host.Run(11, "ollama", port: 11434);
        var control = Control(host);

        await control.StopAsync(Endpoint);
        await control.StartAsync(Endpoint);

        Assert.Equal(new OllamaLaunch(ServerPath, "serve", null), Assert.Single(host.Launches));
    }

    [Fact]
    public async Task Start_does_not_launch_a_second_server()
    {
        var host = new FakeHost();
        host.Run(11, "ollama", port: 11434);
        Assert.Equal(OllamaServerOutcome.AlreadyRunning, (await Control(host).StartAsync(Endpoint)).Outcome);

        host.Responding = false;
        Assert.Equal(OllamaServerOutcome.NotResponding, (await Control(host).StartAsync(Endpoint)).Outcome);
        Assert.Empty(host.Launches);
    }

    [Fact]
    public async Task Start_reports_a_missing_installation()
    {
        var host = new FakeHost();
        host.Installed.Clear();
        Assert.Equal(OllamaServerOutcome.NotInstalled, (await Control(host).StartAsync(Endpoint)).Outcome);
    }

    [Fact]
    public void Listener_tables_are_parsed_for_both_address_families()
    {
        var v4 = new byte[4 + 24];
        v4[0] = 1;
        new byte[] { 127, 0, 0, 1 }.CopyTo(v4, 4 + 4);
        new byte[] { 0x2C, 0xAA }.CopyTo(v4, 4 + 8);
        BitConverter.GetBytes(4711).CopyTo(v4, 4 + 20);
        var row = Assert.Single(TcpTableNative.ParseRows(v4, ipv6: false));
        Assert.Equal((IPAddress.Loopback, 11434, 4711), (row.Local, row.LocalPort, row.Pid));

        var v6 = new byte[4 + 56];
        v6[0] = 1;
        new byte[] { 0x2C, 0xAA }.CopyTo(v6, 4 + 20);
        BitConverter.GetBytes(4712).CopyTo(v6, 4 + 52);
        row = Assert.Single(TcpTableNative.ParseRows(v6, ipv6: true));
        Assert.Equal((IPAddress.IPv6Any, 11434, 4712), (row.Local, row.LocalPort, row.Pid));
    }

    [Theory]
    [InlineData(UiLanguage.English)]
    [InlineData(UiLanguage.German)]
    public void Every_outcome_has_a_message(UiLanguage language)
    {
        var previous = Strings.Current;
        try
        {
            Strings.Set(language);
            foreach (var outcome in Enum.GetNames<OllamaServerOutcome>())
                Assert.NotEqual("server." + outcome, Strings.Get("server." + outcome));
        }
        finally { Strings.Set(previous); }
    }
}
