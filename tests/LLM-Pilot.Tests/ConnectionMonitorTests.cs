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
