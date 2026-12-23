using System.Net;
using System.Runtime.InteropServices;

namespace LLM_Pilot.Core.Network;

/// <summary>
/// P/Invoke against iphlpapi.dll for the Windows TCP connection table.
/// <see cref="GetExtendedTcpTable"/> with <c>TCP_TABLE_OWNER_MODULE_ALL</c> is the only
/// netstat-free way to obtain the <c>OwningPid</c> of a TCP socket; the managed
/// <c>IPGlobalProperties.GetActiveTcpConnections()</c> API does not expose it.
/// </summary>
internal static class TcpTableNative
{
    internal const int AfInet = 2;
    // MIB_TCP_TABLE_CLASS: 8 = TCP_TABLE_OWNER_MODULE_ALL (state, addresses, ports, owning pid).
    internal const int TcpTableOwnerModuleAll = 5; // TCP_TABLE_OWNER_PID_ALL: 24-byte rows, no create timestamp

    [StructLayout(LayoutKind.Sequential)]
    internal struct MibTcpRowOwnerModule
    {
        public uint State;          // MIB_TCP_STATE
        public uint LocalAddr;      // network byte order
        public uint LocalPort;      // network byte order
        public uint RemoteAddr;     // network byte order
        public uint RemotePort;     // network byte order
        public uint OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MibTcpTableOwnerModule
    {
        public uint DwNumEntries;
        // Followed by DwNumEntries rows of MibTcpRowOwnerModule.
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    internal static extern int GetExtendedTcpTable(
        IntPtr pTcpTable, ref int dwOutBufLen, [MarshalAs(UnmanagedType.Bool)] bool sort,
        int af, int tableClass, int reserved);

    /// <summary>Human readable name of a MIB_TCP_STATE value (TCP table states 1..12).</summary>
    internal static string StateName(uint state) => state switch
    {
        1 => "Closed",
        2 => "Listen",
        3 => "SynSent",
        4 => "SynReceived",
        5 => "Established",
        6 => "FinWait1",
        7 => "FinWait2",
        8 => "CloseWait",
        9 => "Closing",
        10 => "TimeWait",
        11 => "Delete",
        12 => "LastAck",
        _ => "State" + state,
    };

    private const int AfInet6 = 23;
    private const int TcpTableOwnerPidListener = 3;

    /// <summary>
    /// PID that accepts connections to a loopback address and port, or null. A socket bound to exactly this
    /// address wins over a wildcard one. Wildcard listeners of Go programs (OLLAMA_HOST=0.0.0.0) are
    /// dual-stack sockets and appear only in the IPv6 table, so both tables are read.
    /// </summary>
    internal static int? FindListener(IPAddress address, int port)
    {
        var listeners = ReadListeners(AfInet).Concat(ReadListeners(AfInet6)).Where(l => l.Port == port).ToList();
        foreach (var candidate in new[] { address, IPAddress.Any, IPAddress.IPv6Any })
            foreach (var listener in listeners)
                if (listener.Address.Equals(candidate)) return listener.Pid;
        return null;
    }

    /// <summary>First IPv4 port a process listens on, or null.</summary>
    internal static int? FindListeningPort(int pid)
    {
        foreach (var listener in ReadListeners(AfInet))
            if (listener.Pid == pid) return listener.Port;
        return null;
    }

    private static List<(IPAddress Address, int Port, int Pid)> ReadListeners(int family)
    {
        const int insufficientBuffer = 122;
        int size = 0;
        int rc = GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, TcpTableOwnerPidListener, 0);
        // The table can grow between the size query and the read.
        for (int attempt = 0; attempt < 5 && rc == insufficientBuffer; attempt++)
        {
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                rc = GetExtendedTcpTable(buffer, ref size, false, family, TcpTableOwnerPidListener, 0);
                if (rc != 0) continue;
                var table = new byte[size];
                Marshal.Copy(buffer, table, 0, size);
                return ParseListeners(table, family == AfInet6);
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
    internal static List<(IPAddress Address, int Port, int Pid)> ParseListeners(byte[] table, bool ipv6)
    {
        var (rowSize, addressAt, addressLength, portAt, pidAt) = ipv6 ? (56, 0, 16, 20, 52) : (24, 4, 4, 8, 20);
        var result = new List<(IPAddress, int, int)>();
        int count = BitConverter.ToInt32(table, 0);
        for (int i = 0; i < count; i++)
        {
            int row = sizeof(int) + i * rowSize;
            if (row + rowSize > table.Length) break;
            result.Add((
                new IPAddress(table.AsSpan(row + addressAt, addressLength)),
                (table[row + portAt] << 8) | table[row + portAt + 1], // network byte order
                BitConverter.ToInt32(table, row + pidAt)));
        }
        return result;
    }
}
