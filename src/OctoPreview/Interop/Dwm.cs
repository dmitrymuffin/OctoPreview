using System;
using System.Runtime.InteropServices;

namespace OctoPreview.Interop;

[StructLayout(LayoutKind.Sequential)]
public struct DWM_THUMBNAIL_PROPERTIES
{
    public int dwFlags;
    public RECT rcDestination;
    public RECT rcSource;
    public byte opacity;
    public bool fVisible;
    public bool fSourceClientAreaOnly;
}

/// <summary>
/// DWM thumbnail relay. The compositor already holds a texture for every live
/// window, so mirroring one costs essentially no CPU and never reads the game's
/// memory - which is exactly why this approach stays policy-safe.
/// </summary>
internal static class Dwm
{
    public const int DWM_TNP_RECTDESTINATION      = 0x00000001;
    public const int DWM_TNP_RECTSOURCE           = 0x00000002;
    public const int DWM_TNP_OPACITY              = 0x00000004;
    public const int DWM_TNP_VISIBLE              = 0x00000008;
    public const int DWM_TNP_SOURCECLIENTAREAONLY = 0x00000010;

    [DllImport("dwmapi.dll", PreserveSig = false)]
    public static extern void DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);

    [DllImport("dwmapi.dll", PreserveSig = false)]
    public static extern void DwmUnregisterThumbnail(IntPtr thumb);

    [DllImport("dwmapi.dll", PreserveSig = false)]
    public static extern void DwmUpdateThumbnailProperties(IntPtr thumb, ref DWM_THUMBNAIL_PROPERTIES props);

    [DllImport("dwmapi.dll", PreserveSig = false)]
    public static extern void DwmQueryThumbnailSourceSize(IntPtr thumb, out SIZE size);

    [DllImport("dwmapi.dll")]
    public static extern int DwmIsCompositionEnabled(out bool enabled);

    /// <summary>
    /// Whether the desktop is composited. Always true on Windows 8 and later,
    /// and worth writing in a report anyway: without it there are no thumbnails
    /// at all, and a tester on a machine with it forced off would otherwise
    /// report "previews are black" with nothing to explain it.
    /// </summary>
    public static bool IsCompositionEnabled()
    {
        try { return DwmIsCompositionEnabled(out var on) == 0 && on; }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); return false; }
    }

    public const int DWMWA_CLOAKED = 14;

    /// <summary>Rounded corners on Windows 11, for a window that draws its own frame. Ignored before Windows 11.</summary>
    public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;

    /// <summary>
    /// Rounds a window's corners, or asks for them square, and says whether
    /// Windows took it: false before Windows 11, which has no such attribute.
    /// </summary>
    public static bool SetCorners(IntPtr hwnd, bool round)
    {
        try
        {
            var value = round ? 2 : 1;   // DWMWCP_ROUND : DWMWCP_DONOTROUND
            return DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref value, sizeof(int)) == 0;
        }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); return false; }
    }

    public static void RoundCorners(IntPtr hwnd)
    {
        try
        {
            var round = 2;   // DWMWCP_ROUND
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
    }

    /// <summary>Asks Windows for a dark title bar. Ignored on builds older than 20H1.</summary>
    public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>
    /// Paints a window's title bar dark. A tool whose every panel is charcoal
    /// should not wear a white cap - and the icon in that cap is drawn for the
    /// ground it sits on, so the ground has to be decided.
    /// </summary>
    public static void UseDarkTitleBar(IntPtr hwnd)
    {
        try
        {
            var on = 1;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            // Older Windows simply keeps the light bar.
        }
    }

    [DllImport("dwmapi.dll")]
    public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    [StructLayout(LayoutKind.Sequential)]
    public struct MARGINS
    {
        public int Left, Right, Top, Bottom;
    }

    /// <summary>
    /// Extends the glass frame into the client area. With every margin at -1 the
    /// whole window becomes a sheet of glass, and anything WPF leaves at zero alpha
    /// shows the desktop through it.
    ///
    /// This is the one route to a see-through overlay that keeps the window
    /// unlayered - and unlayered is not negotiable, because Windows refuses
    /// WS_EX_LAYERED on these windows outright.
    /// </summary>
    [DllImport("dwmapi.dll", PreserveSig = true)]
    public static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);

    /// <summary>
    /// True for windows the shell is hiding rather than showing: suspended UWP
    /// apps, windows on another virtual desktop. They pass IsWindowVisible but
    /// mirror as a blank rectangle, so they must be filtered out by hand.
    /// </summary>
    public static bool IsCloaked(IntPtr hwnd)
    {
        try
        {
            return DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0
                   && cloaked != 0;
        }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); return false; }
    }
}

[StructLayout(LayoutKind.Sequential)]
public struct SIZE
{
    public int cx, cy;
}
