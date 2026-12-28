using System;
using System.Runtime.InteropServices;

namespace OctoPreview.Diagnostics;

/// <summary>
/// The one fault this process cannot live through.
///
/// UCEERR_RENDERTHREADFAILURE is WPF saying its render thread is gone: the
/// graphics device was lost under it - a driver reset, a display change,
/// video memory that nine game clients had already taken. Nothing in the
/// process draws again after it; every window shown or moved from then on
/// throws the same thing, which is the wall of identical entries a tester's
/// errors.log turns into. Catching it and carrying on, as every other fault
/// is caught, leaves an overlay tool with no overlays and a player who does
/// not know why.
///
/// So this one is treated as what it is: the process is done, and the only
/// recovery is a new one. The new one is started with software rendering, so
/// a card that has just failed once is not asked again - the previews
/// themselves are composed by DWM and lose nothing; only this tool's own
/// chrome takes the slower path. The setting stays until somebody unticks it.
/// </summary>
public static class RenderFailure
{
    public const int UceerrRenderThreadFailure = unchecked((int)0x88980406);

    /// <summary>The argument the replacement is started with, so it renders in software from its first window.</summary>
    public const string SoftwareRenderArg = "--software-render";

    /// <summary>The argument that tells the replacement to say why it is here.</summary>
    public const string AfterFailureArg = "--after-render-failure";

    /// <summary>Whether this exception, or one it wraps, is the render thread going away.</summary>
    public static bool Is(Exception? ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
            if (e is COMException && e.HResult == UceerrRenderThreadFailure) return true;
        return false;
    }
}
