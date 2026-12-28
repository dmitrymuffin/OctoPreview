using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace OctoPreview.Clients;

/// <summary>
/// Which clients still hold a connection to the game server.
///
/// This exists because the log is late. At downtime the client loses the
/// server at once and writes "the connection to the server was closed"
/// whenever it gets round to noticing: measured over a year of one player's
/// logs, that line lands anywhere from one to twenty-six minutes after the
/// drop. Meanwhile the window is not hung, not hidden and still titled with
/// the pilot's name, so nothing else in this tool can tell either. The player
/// sees six previews of six frozen clients and no word about why.
///
/// What is asked here is which TCP connections a process on this machine owns
/// - the same shell-level bookkeeping as the process list and the window
/// title. Nothing is read out of the game, nothing is sent to it, and no
/// traffic is inspected: only whether a socket to the game port is open.
/// </summary>
public static class GameConnection
{
    /// <summary>
    /// The port Tranquility listens on. A client behind a restrictive network
    /// can be told to use 443 instead, and those are indistinguishable here
    /// from the half-dozen ordinary web connections every client keeps to
    /// CCP's image and account services - so on such a setup this reports
    /// nothing and the tool falls back to the log, as before.
    /// </summary>
    private const int GamePort = 26000;

    private const int AF_INET = 2;
    private const int TCP_TABLE_OWNER_PID_CONNECTIONS = 4;
    private const uint MIB_TCP_STATE_ESTAB = 5;

    [StructLayout(LayoutKind.Sequential)]
    private struct MIB_TCPROW_OWNER_PID
    {
        public uint state;
        public uint localAddr;
        public uint localPort;
        public uint remoteAddr;
        public uint remotePort;
        public uint owningPid;
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order,
        int family, int tableClass, uint reserved);

    /// <summary>
    /// The process ids holding an established connection to the game port.
    ///
    /// One call for the whole machine rather than one per client: the table is
    /// a few kilobytes and twenty clients would otherwise be twenty round trips
    /// a second on the machines this tool has to be gentle with.
    /// </summary>
    public static HashSet<uint> Connected()
    {
        var found = new HashSet<uint>();

        var size = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref size, false, AF_INET, TCP_TABLE_OWNER_PID_CONNECTIONS, 0);
        if (size <= 0) return found;

        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buffer, ref size, false, AF_INET, TCP_TABLE_OWNER_PID_CONNECTIONS, 0) != 0)
                return found;

            var count = Marshal.ReadInt32(buffer);
            var row = IntPtr.Add(buffer, 4);
            var stride = Marshal.SizeOf<MIB_TCPROW_OWNER_PID>();

            for (var i = 0; i < count; i++)
            {
                var entry = Marshal.PtrToStructure<MIB_TCPROW_OWNER_PID>(row);
                row = IntPtr.Add(row, stride);

                if (entry.state != MIB_TCP_STATE_ESTAB) continue;
                if (Port(entry.remotePort) != GamePort) continue;

                found.Add(entry.owningPid);
            }
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            // A locked-down machine, or the table changing under us. Reporting
            // nothing means the tool falls back to the log, which is the
            // behaviour it had before this existed.
            return new HashSet<uint>();
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return found;
    }

    /// <summary>The port arrives as two bytes in network order inside a 32-bit field.</summary>
    private static int Port(uint raw) => ((int)(raw & 0xFF) << 8) | (int)((raw >> 8) & 0xFF);
}
