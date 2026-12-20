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
}
