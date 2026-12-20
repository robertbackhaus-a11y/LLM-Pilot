using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;

namespace LLM_Pilot.Core.Network;

/// <summary>Where a connection endpoint sits relative to this host.</summary>
public enum ConnectionScope
{
    /// <summary>Loopback (127.0.0.0/8, ::1) - a client on this machine.</summary>
    Local,
    /// <summary>Private address range (RFC 1918) - another host in the LAN.</summary>
    PrivateNetwork,
    /// <summary>Anything else - a host outside the private ranges.</summary>
    Remote,
}

/// <summary>One TCP connection towards the monitored Ollama endpoint.</summary>
public sealed record OllamaConnectionInfo
{
    public required string State { get; init; }
    public required ConnectionScope Scope { get; init; }
    public required string LocalAddress { get; init; }
    public required int LocalPort { get; init; }
    public required string RemoteAddress { get; init; }
    public required int RemotePort { get; init; }
    /// <summary>Owning PID from the TCP table, 0 when Windows does not report it.</summary>
    public required int OwningProcessId { get; init; }
    /// <summary>Process name, null when the PID is unknown or no longer exists.</summary>
    public string? ProcessName { get; init; }
    public bool ProcessResolved => OwningProcessId > 0 && ProcessName is not null;
    public string ProcessText => ProcessName is string n ? $"{n} (PID {OwningProcessId})" : OwningProcessId > 0 ? $"PID {OwningProcessId}" : "unknown";

    /// <summary>TCP state that means a peer is actually connected right now (UX03).</summary>
    public bool IsEstablished => State.Equals("Established", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True when the owning process belongs to LLM-PILOT itself (this process, or a sibling process
    /// with the same executable name). Used to hide our own traffic by default (UX03).
    /// </summary>
    public bool IsOwnProcess => OwningProcessId > 0 &&
        (OwningProcessId == Environment.ProcessId ||
         string.Equals(ProcessName, OwnProcess.ProcessName, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Name of this executable's process, used to recognise our own connections. Empty when unknown.</summary>
public static class OwnProcess
{
    private static readonly Lazy<string> Name = new(() =>
    {
        try { return Process.GetCurrentProcess().ProcessName; }
        catch { return ""; }
    });

    public static string ProcessName => Name.Value;
    public static int ProcessId => Environment.ProcessId;
}

/// <summary>
/// UX03 filter rule for the client connection table. Pure and testable: it only looks at the
/// per-connection markers <see cref="OllamaConnectionInfo.IsOwnProcess"/> and
/// <see cref="OllamaConnectionInfo.IsEstablished"/>.
/// </summary>
public sealed record ConnectionFilterOptions
{
    /// <summary>Keep connections owned by LLM-PILOT itself (default: hide them).</summary>
    public bool ShowOwnConnections { get; init; }

    /// <summary>Keep connections whose TCP state is no longer Established, e.g. TimeWait/CloseWait (default: hide them).</summary>
    public bool ShowNonEstablishedConnections { get; init; }

    /// <summary>Default: only externally relevant, currently established connections.</summary>
    public static ConnectionFilterOptions Recommended { get; } = new()
    {
        ShowOwnConnections = false,
        ShowNonEstablishedConnections = false,
    };

    public static ConnectionFilterOptions From(bool showOwn, bool showNonEstablished) => new()
    {
        ShowOwnConnections = showOwn,
        ShowNonEstablishedConnections = showNonEstablished,
    };

    /// <summary>Preset plus the two explicit switches; "All" ignores both switches.</summary>
    public static ConnectionFilterOptions FromPreset(LLM_Pilot.Core.Models.ConnectionFilterPreset preset, bool showOwn, bool showNonEstablished) =>
        preset switch
        {
            LLM_Pilot.Core.Models.ConnectionFilterPreset.All => new() { ShowOwnConnections = true, ShowNonEstablishedConnections = true },
            LLM_Pilot.Core.Models.ConnectionFilterPreset.ExternalEstablishedOnly => new() { ShowOwnConnections = false, ShowNonEstablishedConnections = false },
            _ => From(showOwn, showNonEstablished),
        };
}

/// <summary>Outcome of applying <see cref="ConnectionFilterOptions"/> to a connection table.</summary>
public sealed record ConnectionFilterResult
{
    public required IReadOnlyList<OllamaConnectionInfo> Visible { get; init; }
    public int Total { get; init; }
    /// <summary>Rows dropped because they belong to LLM-PILOT itself.</summary>
    public int HiddenOwn { get; init; }
    /// <summary>Rows dropped because their TCP state is no longer Established.</summary>
    public int HiddenNonEstablished { get; init; }
    public int HiddenTotal => HiddenOwn + HiddenNonEstablished;
    public int EstablishedVisible => Visible.Count(c => c.IsEstablished);
}

/// <summary>Immutable snapshot of the connection table for one Ollama endpoint.</summary>
public sealed record OllamaConnectionSnapshot
{
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
    public required int Port { get; init; }
    public IReadOnlyList<OllamaConnectionInfo> Connections { get; init; } = Array.Empty<OllamaConnectionInfo>();
    public bool Available { get; init; } = true;
    public string? Error { get; init; }

    public int Total => Connections.Count;
    public int Established => Connections.Count(c => c.IsEstablished);
    public int OwnCount => Connections.Count(c => c.IsOwnProcess);
    public int NonEstablishedCount => Connections.Count(c => !c.IsEstablished);
    public int LocalCount => Connections.Count(c => c.Scope == ConnectionScope.Local);
    public int RemoteCount => Connections.Count(c => c.Scope != ConnectionScope.Local);
    public int WithProcess => Connections.Count(c => c.ProcessResolved);
}

/// <summary>
/// F06: enumerates TCP connections towards the configured Ollama endpoint.
/// Primary source: <c>GetExtendedTcpTable(TCP_TABLE_OWNER_MODULE_ALL)</c> via iphlpapi.dll,
/// which is the only netstat-free way to get the owning PID; the managed
/// <see cref="IPGlobalProperties.GetActiveTcpConnections()"/> is the fallback (no PID there).
/// Polling happens on a background thread; the UI only reads <see cref="Latest"/>.
/// </summary>
public sealed class ConnectionMonitor : IDisposable
{
    private readonly object _gate = new();
    private Timer? _timer;
    private volatile OllamaConnectionSnapshot _latest = new()
    {
        Port = 0,
        Connections = Array.Empty<OllamaConnectionInfo>(),
        Available = false,
        Error = "not polled yet",
    };
    private volatile string _endpoint;
    private int _intervalMs;
    private int _busy;
    private bool _running;

    public ConnectionMonitor(string endpoint, int intervalMs)
    {
        _endpoint = endpoint ?? "";
        _intervalMs = Math.Clamp(intervalMs, 500, 3600_000);
    }

    public OllamaConnectionSnapshot Latest => _latest;
    public string Endpoint => _endpoint;

    public int IntervalMs
    {
        get => Volatile.Read(ref _intervalMs);
        set
        {
            var v = Math.Clamp(value, 500, 3600_000);
            if (Volatile.Read(ref _intervalMs) == v) return;
            Volatile.Write(ref _intervalMs, v);
            lock (_gate) { if (_running) _timer?.Change(v, v); }
        }
    }

    public void SetEndpoint(string endpoint)
    {
        var e = endpoint?.Trim() ?? "";
        if (string.Equals(e, _endpoint, StringComparison.OrdinalIgnoreCase)) return;
        _endpoint = e;
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_running) return;
            _running = true;
        }
        Tick();
        lock (_gate)
        {
            _timer ??= new Timer(_ => Tick(), null, Timeout.Infinite, Timeout.Infinite);
            _timer.Change(IntervalMs, IntervalMs);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (!_running) return;
            _running = false;
            _timer?.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    public void RefreshAsync() => Task.Run(Tick);

    private void Tick()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            _latest = Collect(_endpoint);
        }
        catch (Exception ex)
        {
            _latest = _latest with { Available = false, Error = ex.Message, Timestamp = DateTimeOffset.Now };
        }
        finally { Volatile.Write(ref _busy, 0); }
    }

    /// <summary>Pure collection routine (also used by tests).</summary>
    public static OllamaConnectionSnapshot Collect(string endpoint)
    {
        var port = ExtractPort(endpoint);
        var native = CollectNative(port, out string? error);
        if (native is not null)
            return new OllamaConnectionSnapshot { Port = port, Connections = native, Available = true, Error = error };

        // iphlpapi failed (access denied, unexpected layout): managed fallback without PID.
        var managed = CollectManaged(port);
        return new OllamaConnectionSnapshot
        {
            Port = port,
            Connections = managed,
            Available = true,
            Error = error is null ? "native TCP table unavailable; managed fallback (no owning PID)" : error,
        };
    }

    /// <summary>
    /// Applies the UX03 filter rule to an already collected connection table. A row is hidden when it
    /// belongs to LLM-PILOT itself and own connections are switched off, or when its TCP state is not
    /// Established and non-established connections are switched off. Order is preserved.
    /// </summary>
    public static ConnectionFilterResult ApplyFilter(IEnumerable<OllamaConnectionInfo> connections, ConnectionFilterOptions options)
    {
        ArgumentNullException.ThrowIfNull(connections);
        ArgumentNullException.ThrowIfNull(options);

        var visible = new List<OllamaConnectionInfo>();
        int total = 0, hiddenOwn = 0, hiddenNonEstablished = 0;
        foreach (var c in connections)
        {
            total++;
            bool ownHidden = !options.ShowOwnConnections && c.IsOwnProcess;
            bool inactiveHidden = !options.ShowNonEstablishedConnections && !c.IsEstablished;
            if (ownHidden) hiddenOwn++;
            else if (inactiveHidden) hiddenNonEstablished++;
            else visible.Add(c);
        }
        return new ConnectionFilterResult
        {
            Visible = visible,
            Total = total,
            HiddenOwn = hiddenOwn,
            HiddenNonEstablished = hiddenNonEstablished,
        };
    }

    public static int ExtractPort(string? endpoint)
    {
        var e = (endpoint ?? "").Trim();
        if (e.Length == 0) e = "http://127.0.0.1:11434";
        if (!System.Uri.TryCreate(e, UriKind.Absolute, out var uri)) return 11434;
        return uri.Port > 0 ? uri.Port : (uri.Scheme == "https" ? 443 : 80);
    }

    private static List<OllamaConnectionInfo>? CollectNative(int port, out string? error)
    {
        error = null;
        int size = 0;
        int rc = TcpTableNative.GetExtendedTcpTable(IntPtr.Zero, ref size, false, TcpTableNative.AfInet, TcpTableNative.TcpTableOwnerModuleAll, 0);
        if (rc == 0 && size <= 0) return new List<OllamaConnectionInfo>(); // genuinely empty table
        if (rc != 122 || size <= 0)
        {
            error = "GetExtendedTcpTable failed, Win32 error " + rc;
            return null;
        }

        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            rc = TcpTableNative.GetExtendedTcpTable(buffer, ref size, false, TcpTableNative.AfInet, TcpTableNative.TcpTableOwnerModuleAll, 0);
            if (rc != 0)
            {
                error = "GetExtendedTcpTable failed on second call, Win32 error " + rc;
                return null;
            }

            var result = new List<OllamaConnectionInfo>();
            int numEntries = Marshal.ReadInt32(buffer, 0);
            int rowSize = Marshal.SizeOf<TcpTableNative.MibTcpRowOwnerModule>();
            for (int i = 0; i < numEntries; i++)
            {
                int o = sizeof(int) + i * rowSize;
                if (o + rowSize > size) break;
                uint state = (uint)Marshal.ReadInt32(buffer, o);
                uint localAddr = (uint)Marshal.ReadInt32(buffer, o + 4);
                uint localPort = (uint)Marshal.ReadInt32(buffer, o + 8);
                uint remoteAddr = (uint)Marshal.ReadInt32(buffer, o + 12);
                uint remotePort = (uint)Marshal.ReadInt32(buffer, o + 16);
                uint pid = (uint)Marshal.ReadInt32(buffer, o + 20);
                int rp = ToHostPort(remotePort);
                if (rp != port) continue;
                int lp = ToHostPort(localPort);
                result.Add(new OllamaConnectionInfo
                {
                    State = TcpTableNative.StateName(state),
                    Scope = Classify(remoteAddr),
                    LocalAddress = FormatAddress(localAddr),
                    LocalPort = lp,
                    RemoteAddress = FormatAddress(remoteAddr),
                    RemotePort = rp,
                    OwningProcessId = (int)pid,
                    ProcessName = ResolveProcessName((int)pid),
                });
            }
            return result;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static List<OllamaConnectionInfo> CollectManaged(int port)
    {
        var result = new List<OllamaConnectionInfo>();
        try
        {
            foreach (var c in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections())
            {
                if (c.RemoteEndPoint.Port != port) continue;
                var remote = c.RemoteEndPoint.Address;
                result.Add(new OllamaConnectionInfo
                {
                    State = c.State.ToString(),
                    Scope = ClassifyAddress(remote),
                    LocalAddress = c.LocalEndPoint.Address.ToString(),
                    LocalPort = c.LocalEndPoint.Port,
                    RemoteAddress = remote.ToString(),
                    RemotePort = port,
                    OwningProcessId = 0,
                    ProcessName = null,
                });
            }
        }
        catch { /* reported as empty */ }
        return result;
    }

    /// <summary>
    /// Decodes a port DWORD from the native TCP table. Ports are stored in network (big endian)
    /// byte order, so the port sits in the two low bytes reversed: a connection to port 11434 reads
    /// back as 0x0000AA2C and one to port 443 as 0x0000BB01. A full 32-bit byte swap - or
    /// <see cref="IPAddress.NetworkToHostOrder(long)"/>, which swaps all eight bytes - moves the
    /// value out of the port range and made every row look foreign, so the table always appeared
    /// empty. Verified against the live table on 2026-12-20.
    /// </summary>
    internal static int ToHostPort(uint raw)
    {
        // Keep the port unsigned: values above 32767 would otherwise show up as negative.
        return (ushort)IPAddress.NetworkToHostOrder((short)(ushort)raw);
    }

    /// <summary>Classifies a native TCP-table address (stored in network byte order) as local/private/remote.</summary>
    internal static ConnectionScope Classify(uint addrNetworkOrder)
    {
        var bytes = BitConverter.GetBytes(addrNetworkOrder);
        if (addrNetworkOrder == 0) return ConnectionScope.Local;
        if (bytes[0] == 127) return ConnectionScope.Local;
        return IsPrivate(bytes) ? ConnectionScope.PrivateNetwork : ConnectionScope.Remote;
    }

    /// <summary>Classifies a managed address: loopback is local, RFC 1918 is a LAN peer, anything else remote.</summary>
    public static ConnectionScope ClassifyAddress(IPAddress address)
    {
        if (IPAddress.IsLoopback(address)) return ConnectionScope.Local;
        var bytes = address.GetAddressBytes();
        if (address.AddressFamily != AddressFamily.InterNetwork) return ConnectionScope.PrivateNetwork;
        return IsPrivate(bytes) ? ConnectionScope.PrivateNetwork : ConnectionScope.Remote;
    }

    private static bool IsPrivate(byte[] b) =>
        b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168);

    internal static string FormatAddress(uint addrNetworkOrder)
    {
        var bytes = BitConverter.GetBytes(addrNetworkOrder);
        return new IPAddress(bytes).ToString();
    }

    private static string? ResolveProcessName(int pid)
    {
        if (pid <= 0) return null;
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.ProcessName;
        }
        catch { return null; }
    }

    public void Dispose()
    {
        Stop();
        _timer?.Dispose();
        _timer = null;
    }
}
