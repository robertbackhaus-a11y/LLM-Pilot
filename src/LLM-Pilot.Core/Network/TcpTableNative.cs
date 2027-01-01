using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace LLM_Pilot.Core.Network;

/// <summary>One row of the Windows TCP table. IPv4 clients of an IPv6 socket are shown with their IPv4 address.</summary>
internal sealed record TcpRow(TcpState State, IPAddress Local, int LocalPort, IPAddress Remote, int RemotePort, int Pid);

/// <summary>
/// P/Invoke against iphlpapi.dll for the Windows TCP connection table.
/// <see cref="GetExtendedTcpTable"/> with <c>TCP_TABLE_OWNER_PID_*</c> is the only
/// netstat-free way to obtain the <c>OwningPid</c> of a TCP socket; the managed
/// <c>IPGlobalProperties.GetActiveTcpConnections()</c> API does not expose it.
/// </summary>
internal static class TcpTableNative
{
    private const int AfInet = 2;

    [DllImport("iphlpapi.dll", SetLastError = true)]
    internal static extern int GetExtendedTcpTable(
        IntPtr pTcpTable, ref int dwOutBufLen, [MarshalAs(UnmanagedType.Bool)] bool sort,
        int af, int tableClass, int reserved);

    private const int AfInet6 = 23;
    private const int TcpTableOwnerPidListener = 3;
    private const int TcpTableOwnerPidAll = 5;

    /// <summary>
    /// PID that accepts connections to a loopback address and port, or null. A socket bound to exactly this
    /// address wins over a wildcard one. Wildcard listeners of Go programs (OLLAMA_HOST=0.0.0.0) are
    /// dual-stack sockets and appear only in the IPv6 table, so both tables are read.
    /// </summary>
    internal static int? FindListener(IPAddress address, int port)
    {
        var listeners = ReadListeners(AfInet).Concat(ReadListeners(AfInet6)).Where(l => l.LocalPort == port).ToList();
        foreach (var candidate in new[] { address, IPAddress.Any, IPAddress.IPv6Any })
            foreach (var listener in listeners)
                if (listener.Local.Equals(candidate)) return listener.Pid;
        return null;
    }

    /// <summary>First IPv4 port a process listens on, or null.</summary>
    internal static int? FindListeningPort(int pid)
    {
        foreach (var listener in ReadListeners(AfInet))
            if (listener.Pid == pid) return listener.LocalPort;
        return null;
    }

    private static List<TcpRow> ReadListeners(int family) => ReadRows(family, TcpTableOwnerPidListener);

    /// <summary>All connections, IPv4 and IPv6: a server on all addresses also accepts IPv6 clients.</summary>
    internal static List<TcpRow> ReadConnections()
    {
        var rows = ReadRows(AfInet, TcpTableOwnerPidAll);
        try { rows.AddRange(ReadRows(AfInet6, TcpTableOwnerPidAll)); }
        catch (System.ComponentModel.Win32Exception) { /* without IPv6 the IPv4 rows still count */ }
        return rows;
    }

    private static List<TcpRow> ReadRows(int family, int tableClass)
    {
        const int insufficientBuffer = 122;
        int size = 0;
        int rc = GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, tableClass, 0);
        // The table can grow between the size query and the read.
        for (int attempt = 0; attempt < 5 && rc == insufficientBuffer; attempt++)
        {
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                rc = GetExtendedTcpTable(buffer, ref size, false, family, tableClass, 0);
                if (rc != 0) continue;
                var table = new byte[size];
                Marshal.Copy(buffer, table, 0, size);
                return ParseRows(table, family == AfInet6);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        if (rc != 0) throw new System.ComponentModel.Win32Exception(rc);
        return new();
    }

    /// <summary>
    /// MIB_TCPROW_OWNER_PID (24 bytes: state, local address, local port, remote address, remote port, pid) and
    /// MIB_TCP6ROW_OWNER_PID (56 bytes: local address, scope, port, remote address, scope, port, state, pid).
    /// </summary>
    internal static List<TcpRow> ParseRows(byte[] table, bool ipv6)
    {
        var (rowSize, stateAt, addressLength, localAt, localPortAt, remoteAt, remotePortAt, pidAt) =
            ipv6 ? (56, 48, 16, 0, 20, 24, 44, 52) : (24, 0, 4, 4, 8, 12, 16, 20);
        var result = new List<TcpRow>();
        int count = BitConverter.ToInt32(table, 0);
        for (int i = 0; i < count; i++)
        {
            int row = sizeof(int) + i * rowSize;
            if (row + rowSize > table.Length) break;
            IPAddress Address(int at)
            {
                var address = new IPAddress(table.AsSpan(row + at, addressLength));
                return address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
            }
            int Port(int at) => (table[row + at] << 8) | table[row + at + 1]; // network byte order
            result.Add(new TcpRow((TcpState)BitConverter.ToInt32(table, row + stateAt),
                Address(localAt), Port(localPortAt), Address(remoteAt), Port(remotePortAt), BitConverter.ToInt32(table, row + pidAt)));
        }
        return result;
    }
}
