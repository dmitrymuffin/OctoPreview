using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace OctoPreview.Diagnostics;

/// <summary>
/// Every process on the machine at one instant, the way Task Manager reads it:
/// one call to the kernel's process list, no process opened.
///
/// That is what makes it honest where asking each process was not. Asking
/// needs a handle, and a handle is refused for what runs above us - a client
/// started as administrator, or dwm.exe, which draws every preview and so is
/// where their real cost lands. The list holds them all anyway: processor
/// time, and the memory Task Manager calls "Memory" (the private working set)
/// rather than the larger commit charge this tool used to show.
///
/// Read-only metadata of the operating system's own bookkeeping; nothing of
/// any process is read or touched.
/// </summary>
public static class ProcessSnapshot
{
    /// <summary>One process: who, how much processor time so far, how much memory.</summary>
    public readonly record struct Entry(
        int Pid, string Name, int Session,
        long CpuTicks,              // user + kernel, in 100 ns units, since it started
        long PrivateWorkingSet,     // bytes - Task Manager's "Memory"
        long WorkingSet,            // bytes, shared pages included
        long Commit);               // bytes - private bytes, what "private MB" used to be

    private const int SystemProcessInformation = 5;
    private const uint StatusInfoLengthMismatch = 0xC0000004;

    [DllImport("ntdll.dll")]
    private static extern uint NtQuerySystemInformation(int infoClass, IntPtr buffer, int length, out int returned);

    // Offsets into SYSTEM_PROCESS_INFORMATION on 64-bit Windows. Stable since
    // Vista; pinned by a test that reads this process both ways.
    private const int OffNext = 0x00;
    private const int OffPrivateWorkingSet = 0x08;
    private const int OffUserTime = 0x28;
    private const int OffKernelTime = 0x30;
    private const int OffNameLength = 0x38;
    private const int OffNameBuffer = 0x40;
    private const int OffPid = 0x50;
    private const int OffSession = 0x64;
    private const int OffWorkingSet = 0x90;
    private const int OffPrivatePageCount = 0xC8;

    private static IntPtr _buffer;
    private static int _size = 1 << 20;
    private static readonly object Gate = new();

    /// <summary>The whole list, or an empty one if the kernel would not give it.</summary>
    public static List<Entry> Take()
    {
        var list = new List<Entry>(400);
        if (IntPtr.Size != 8) return list;

        lock (Gate)
        {
            for (var tries = 0; tries < 5; tries++)
            {
                if (_buffer == IntPtr.Zero) _buffer = Marshal.AllocHGlobal(_size);

                var status = NtQuerySystemInformation(SystemProcessInformation, _buffer, _size, out var needed);
                if (status == StatusInfoLengthMismatch)
                {
                    // Processes come and go between the two calls: room to spare.
                    Marshal.FreeHGlobal(_buffer);
                    _buffer = IntPtr.Zero;
                    _size = Math.Max(_size * 2, needed + (needed >> 2));
                    continue;
                }

                if (status != 0) return list;

                var at = _buffer;
                while (true)
                {
                    var length = (ushort)Marshal.ReadInt16(at, OffNameLength);
                    var name = Marshal.ReadIntPtr(at, OffNameBuffer) is var ptr && ptr != IntPtr.Zero && length > 0
                        ? Marshal.PtrToStringUni(ptr, length / 2)
                        : "Idle";

                    list.Add(new Entry(
                        Pid: (int)Marshal.ReadIntPtr(at, OffPid).ToInt64(),
                        Name: name,
                        Session: Marshal.ReadInt32(at, OffSession),
                        CpuTicks: Marshal.ReadInt64(at, OffUserTime) + Marshal.ReadInt64(at, OffKernelTime),
                        PrivateWorkingSet: Marshal.ReadInt64(at, OffPrivateWorkingSet),
                        WorkingSet: Marshal.ReadInt64(at, OffWorkingSet),
                        Commit: Marshal.ReadInt64(at, OffPrivatePageCount)));

                    var next = Marshal.ReadInt32(at, OffNext);
                    if (next == 0) break;
                    at += next;
                }

                return list;
            }
        }

        return list;
    }
}
