using System;
using System.Runtime.InteropServices;
using System.Windows;

namespace OctoPreview.Input;

/// <summary>Receives wheel messages in OLE's drag loop, only on this UI thread and only for one drag.</summary>
internal sealed class DragWheel : IDisposable
{
    private const int MouseHook = 7, MouseWheel = 0x020A;
    private readonly HookProc _proc;
    private readonly Func<Point, int, bool> _scroll;
    private IntPtr _hook;

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseData
    {
        public int X, Y;
        public IntPtr Window;
        public uint HitTest;
        public UIntPtr Extra;
        public uint Data;
    }

    private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookExW(int hook, HookProc callback, IntPtr module, uint thread);
    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    public DragWheel(Func<Point, int, bool> scroll)
    {
        _scroll = scroll;
        _proc = OnMouse;
        _hook = SetWindowsHookExW(MouseHook, _proc, IntPtr.Zero, GetCurrentThreadId());
    }

    private IntPtr OnMouse(int code, IntPtr message, IntPtr data)
    {
        if (code == 0 && message.ToInt32() == MouseWheel)
        {
            try
            {
                var mouse = Marshal.PtrToStructure<MouseData>(data);
                if (_scroll(new Point(mouse.X, mouse.Y), unchecked((short)(mouse.Data >> 16)))) return new IntPtr(1);
            }
            catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        }
        return CallNextHookEx(_hook, code, message, data);
    }

    public void Dispose()
    {
        if (_hook == IntPtr.Zero) return;
        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }
}
