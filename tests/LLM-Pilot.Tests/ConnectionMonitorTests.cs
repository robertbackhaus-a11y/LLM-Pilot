using System.Net.Sockets;
using LLM_Pilot.Core.Network;
using LLM_Pilot.Core.Ollama;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// F06: the connection table must show at least our own TCP connection to the
/// Ollama port, with PID and process name resolved from the native TCP table.
/// </summary>
public class ConnectionMonitorTests
{
    private static string Endpoint()
    {
        var configured = Environment.GetEnvironmentVariable("LLM_PILOT_OLLAMA_ENDPOINT");
        return string.IsNullOrWhiteSpace(configured) ? "http://127.0.0.1:11434" : configured.Trim();
    }

    private static int PortOf(string endpoint)
    {
        var uri = new System.Uri(endpoint);
        return uri.Port > 0 ? uri.Port : (uri.Scheme == "https" ? 443 : 80);
    }

    [Fact]
    public void Native_tcp_table_reports_own_connection_with_pid()
    {
        var endpoint = Endpoint();
        var port = PortOf(endpoint);
        using var socket = new TcpClient();
        if (!TryConnect(socket, endpoint, port)) return; // Ollama not running here - nothing to assert

        using var monitor = new ConnectionMonitor(endpoint, 500);
        monitor.Start();
        var snapshot = WaitFor(() => monitor.Latest, s => s.Available && s.Total > 0, TimeSpan.FromSeconds(10));

        Assert.NotNull(snapshot);
        Assert.True(snapshot!.Total > 0, "no TCP connections to the Ollama port were found; error=" + snapshot.Error + "; total=" + snapshot.Total + "; port=" + port);
        Assert.Contains(snapshot.Connections, c => c.OwningProcessId == Environment.ProcessId);
        Assert.Contains(snapshot.Connections, c => c.ProcessName is string n && n.Length > 0);
        Assert.Contains(snapshot.Connections, c => c.Scope == ConnectionScope.Local);
        Assert.Contains(snapshot.Connections, c => c.State.Equals("Established", StringComparison.OrdinalIgnoreCase)
                                                   || c.State.Equals("TimeWait", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Snapshot_classifies_loopback_as_local()
    {
        var scope = ConnectionMonitor.ClassifyAddress(System.Net.IPAddress.Parse("127.0.0.1"));
        Assert.Equal(ConnectionScope.Local, scope);
        Assert.Equal(ConnectionScope.PrivateNetwork, ConnectionMonitor.ClassifyAddress(System.Net.IPAddress.Parse("192.168.1.20")));
        Assert.Equal(ConnectionScope.Remote, ConnectionMonitor.ClassifyAddress(System.Net.IPAddress.Parse("8.8.8.8")));
    }

    /// <summary>
    /// UX03: the filter rule hides LLM-PILOT's own connections and TCP states that are no longer
    /// established, checked against a purely synthetic connection table (no network needed).
    /// </summary>
    [Fact]
    public void Filter_hides_own_and_non_established_connections()
    {
        var ownName = "LLM-Pilot";
        var rows = new[]
        {
            Row("Established", ownName, 4242),        // our own process -> hidden by default
            Row("Established", "python.exe", 51000),  // external client -> shown
            Row("TimeWait", "python.exe", 51001),     // not established -> hidden by default
            Row("CloseWait", ownName, 51002),         // own AND not established -> hidden once (own wins)
            Row("Established", "ollama.exe", 51003),  // local client -> shown
        };

        var recommended = ConnectionMonitor.ApplyFilter(rows, ConnectionFilterOptions.Recommended);
        Assert.Equal(5, recommended.Total);
        Assert.Equal(2, recommended.Visible.Count);
        Assert.Equal(2, recommended.HiddenOwn);          // own rows (established + close-wait)
        Assert.Equal(1, recommended.HiddenNonEstablished); // python TimeWait row
        Assert.All(recommended.Visible, c => Assert.True(c.IsEstablished));
        Assert.DoesNotContain(recommended.Visible, c => c.IsOwnProcess);
        Assert.Equal(2, recommended.EstablishedVisible);

        // Explicit switches: show own connections only.
        var ownOnly = ConnectionMonitor.ApplyFilter(rows, ConnectionFilterOptions.From(showOwn: true, showNonEstablished: false));
        Assert.Equal(3, ownOnly.Visible.Count); // own established, own CloseWait, python established
        Assert.All(ownOnly.Visible, c => Assert.True(c.IsEstablished));
        Assert.Equal(0, ownOnly.HiddenOwn);
        Assert.Equal(2, ownOnly.HiddenNonEstablished); // python TimeWait + own CloseWait

        // Show non-established states only.
        var inactive = ConnectionMonitor.ApplyFilter(rows, ConnectionFilterOptions.From(showOwn: false, showNonEstablished: true));
        Assert.Equal(3, inactive.Visible.Count); // python established, python TimeWait, own CloseWait
        Assert.All(inactive.Visible, c => Assert.False(c.IsOwnProcess));
        Assert.Equal(2, inactive.HiddenOwn); // own established + own CloseWait (own check wins)
        Assert.Equal(0, inactive.HiddenNonEstablished);

        // Preset "All" ignores both switches.
        var all = ConnectionMonitor.ApplyFilter(rows, ConnectionFilterOptions.FromPreset(LLM_Pilot.Core.Models.ConnectionFilterPreset.All, showOwn: false, showNonEstablished: false));
        Assert.Equal(5, all.Visible.Count);
        Assert.Equal(0, all.HiddenTotal);

        // Preset ExternalEstablishedOnly behaves like the recommended default.
        var external = ConnectionMonitor.ApplyFilter(rows, ConnectionFilterOptions.FromPreset(LLM_Pilot.Core.Models.ConnectionFilterPreset.ExternalEstablishedOnly, showOwn: true, showNonEstablished: true));
        Assert.Equal(2, external.Visible.Count);
        Assert.Equal(3, external.HiddenTotal);
    }

    /// <summary>Config defaults must match the UX03 requirement: own connections off, non-established off.</summary>
    [Fact]
    public void Config_defaults_hide_own_and_inactive_connections()
    {
        var config = new LLM_Pilot.Core.Models.AppConfig();
        Assert.False(config.ShowOwnConnections);
        Assert.False(config.ShowNonEstablishedConnections);
        Assert.Equal(LLM_Pilot.Core.Models.ConnectionFilterPreset.Recommended, config.ConnectionFilter);
    }

    private static OllamaConnectionInfo Row(string state, string? processName, int remotePort) => new()
    {
        State = state,
        Scope = ConnectionScope.Local,
        LocalAddress = "127.0.0.1",
        LocalPort = 51500,
        RemoteAddress = "127.0.0.1",
        RemotePort = remotePort,
        OwningProcessId = processName == "LLM-Pilot" ? Environment.ProcessId : 4000 + remotePort,
        ProcessName = processName,
    };

    private static bool TryConnect(TcpClient client, string endpoint, int port)
    {
        try
        {
            client.Connect("127.0.0.1", port);
            return true;
        }
        catch
        {
            try { client.Connect("localhost", port); return true; } catch { return false; }
        }
    }

    private static T? WaitFor<T>(Func<T> read, Func<T, bool> predicate, TimeSpan timeout)
        where T : class
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var value = read();
            if (predicate(value)) return value;
            Thread.Sleep(200);
        }
        return read();
    }
}
