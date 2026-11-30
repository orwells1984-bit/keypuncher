using System.Diagnostics;
using System.Runtime.InteropServices;
using Keypuncher.Core;

namespace Keypuncher.Platform.Windows;

/// <summary>
/// Finds the processes talking to a local port from Windows' TCP tables, and suspends and resumes them whole the way
/// a debugger does (<c>NtSuspendProcess</c>, <c>NtResumeProcess</c>). See <see cref="OllamaUsersPause"/>.
/// </summary>
public sealed class ProcessControl : IProcessControl
{
    private const int AF_INET = 2;
    private const int AF_INET6 = 23;
    private const int TCP_TABLE_OWNER_PID_CONNECTIONS = 4;
    private const uint MIB_TCP_STATE_CLOSED = 1;
    private const uint MIB_TCP_STATE_TIME_WAIT = 11;
    private const uint PROCESS_SUSPEND_RESUME = 0x0800;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    public IReadOnlyCollection<int> ClientsOf(int port)
    {
        var pids = new HashSet<int>();
        // IPv4: dwNumEntries, then rows of state, local address, local port, remote address, remote port, owning pid.
        foreach (var row in Rows(AF_INET, 24))
        {
            var state = BitConverter.ToUInt32(row, 0);
            var remote = row.AsSpan(12, 4);
            if (Port(BitConverter.ToUInt32(row, 16)) == port && remote[0] == 127 && Live(state))
                pids.Add((int)BitConverter.ToUInt32(row, 20));
        }
        // IPv6: local address (16), scope, port; remote address (16), scope, port; state; owning pid.
        foreach (var row in Rows(AF_INET6, 56))
        {
            var remote = row.AsSpan(24, 16);
            var loopback = remote[..15].IndexOfAnyExcept((byte)0) < 0 && remote[15] == 1;
            if (Port(BitConverter.ToUInt32(row, 44)) == port && loopback && Live(BitConverter.ToUInt32(row, 48)))
                pids.Add((int)BitConverter.ToUInt32(row, 52));
        }
        pids.Remove(0);
        return pids;

        static bool Live(uint state) => state is not MIB_TCP_STATE_CLOSED and not MIB_TCP_STATE_TIME_WAIT;
        // The port sits in network byte order in the low two bytes.
        static int Port(uint raw) => (int)(((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF));
    }

    public LocalProcess? Describe(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            if (p.HasExited) return null;
            string? path = null;
            try { path = p.MainModule?.FileName; } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            long started;
            // Without a start time a later process given the same id could not be told apart, so it is not paused.
            try { started = p.StartTime.ToUniversalTime().Ticks; } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { started = 0; }
            return new LocalProcess(pid, started, p.ProcessName, path);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    public bool Suspend(int pid) => WithHandle(pid, h => NtSuspendProcess(h) == 0);

    public bool Resume(int pid) => WithHandle(pid, h => NtResumeProcess(h) == 0);

    public bool IsAlive(int pid, long startedTicks)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited && Math.Abs(p.StartTime.ToUniversalTime().Ticks - startedTicks) < TimeSpan.TicksPerSecond;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static bool WithHandle(int pid, Func<IntPtr, bool> act)
    {
        var h = OpenProcess(PROCESS_SUSPEND_RESUME | PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (h == IntPtr.Zero) return false;
        try { return act(h); }
        finally { CloseHandle(h); }
    }

    /// <summary>The rows of one of Windows' TCP tables with owning processes, each as its bytes.</summary>
    private static List<byte[]> Rows(int family, int rowSize)
    {
        var rows = new List<byte[]>();
        var size = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, TCP_TABLE_OWNER_PID_CONNECTIONS, 0);
        for (var attempt = 0; attempt < 3 && size > 0; attempt++)
        {
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                var result = GetExtendedTcpTable(buffer, ref size, false, family, TCP_TABLE_OWNER_PID_CONNECTIONS, 0);
                if (result == 122) continue; // ERROR_INSUFFICIENT_BUFFER: the table grew; size now says by how much.
                if (result != 0) return rows;
                var count = Marshal.ReadInt32(buffer);
                for (var i = 0; i < count; i++)
                {
                    var row = new byte[rowSize];
                    Marshal.Copy(buffer + 4 + i * rowSize, row, 0, rowSize);
                    rows.Add(row);
                }
                return rows;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        return rows;
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int pdwSize, bool bOrder, int ulAf, int tableClass, uint reserved);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("ntdll.dll")]
    private static extern int NtSuspendProcess(IntPtr process);

    [DllImport("ntdll.dll")]
    private static extern int NtResumeProcess(IntPtr process);
}
