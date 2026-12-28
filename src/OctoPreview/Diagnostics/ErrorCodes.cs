using System;
using System.Collections.Generic;

namespace OctoPreview.Diagnostics;

/// <summary>
/// An error's code, in the form a search finds: "0x80263001 DWM_E_COMPOSITIONDISABLED".
///
/// A message is translated, reworded between Windows builds and cut short in a
/// log line; the code is the same on every machine. Every caught and thrown
/// exception in the dev log and every entry in errors.log carries one, so a
/// tester's report and the next one with the same fault can be told apart from
/// two different faults that happen to read alike.
/// </summary>
public static class ErrorCodes
{
    /// <summary>The names worth knowing on sight - the ones this tool's calls actually meet.</summary>
    private static readonly Dictionary<uint, string> Names = new()
    {
        [0x80004005] = "E_FAIL",
        [0x80004002] = "E_NOINTERFACE",
        [0x80004003] = "E_POINTER",
        [0x80004004] = "E_ABORT",
        [0x8000FFFF] = "E_UNEXPECTED",
        [0x80070002] = "FILE_NOT_FOUND",
        [0x80070003] = "PATH_NOT_FOUND",
        [0x80070005] = "E_ACCESSDENIED",
        [0x80070006] = "E_HANDLE",
        [0x8007000E] = "E_OUTOFMEMORY",
        [0x80070020] = "SHARING_VIOLATION",
        [0x80070021] = "LOCK_VIOLATION",
        [0x80070057] = "E_INVALIDARG",
        [0x80070070] = "DISK_FULL",
        [0x800705B4] = "TIMEOUT",
        [0x80070578] = "INVALID_WINDOW_HANDLE",
        [0x80070581] = "HOTKEY_ALREADY_REGISTERED",
        [0x80263001] = "DWM_E_COMPOSITIONDISABLED",
        [0x80263002] = "DWM_E_REMOTING_NOT_SUPPORTED",
        [0x80263003] = "DWM_E_NO_REDIRECTION_SURFACE_AVAILABLE",
        [0x80263004] = "DWM_E_NOT_QUEUING_PRESENTS",
        [0x80263005] = "DWM_E_ADAPTER_NOT_FOUND",
        [0x88980406] = "UCEERR_RENDERTHREADFAILURE",
        [0x80131509] = "INVALID_OPERATION",
        [0x80131500] = "EXCEPTION",
        [0x80131501] = "SYSTEM",
        [0x80131502] = "ARGUMENT_OUT_OF_RANGE",
        [0x80131515] = "NOT_SUPPORTED",
        [0x80131620] = "IO",
        [0x80131622] = "OBJECT_DISPOSED",
        [0x80131623] = "PLATFORM_NOT_SUPPORTED",
        [0x8013153B] = "OPERATION_CANCELED",
        [0x80070015] = "DEVICE_NOT_READY",
        [0xC00D11B1] = "NS_E_WMP_FILE_OPEN_FAILED",
        [0xC00D36C4] = "MF_E_UNSUPPORTED_BYTESTREAM_TYPE",
    };

    /// <summary>"0x80070005 E_ACCESSDENIED", or the bare hex for a code with no name here.</summary>
    public static string Of(int hresult)
    {
        var code = unchecked((uint)hresult);
        return Names.TryGetValue(code, out var name) ? $"0x{code:X8} {name}" : $"0x{code:X8}";
    }

    /// <summary>The code an exception carries, innermost first when it only wraps another.</summary>
    public static string Of(Exception ex)
    {
        var inner = ex;
        while (inner is System.Reflection.TargetInvocationException or AggregateException && inner.InnerException is not null)
            inner = inner.InnerException;

        return Of(inner.HResult);
    }

    /// <summary>A Win32 error number from GetLastError, as its HRESULT form names it: 5 -> "0x80070005 E_ACCESSDENIED".</summary>
    public static string OfWin32(int error) =>
        error == 0 ? "0 OK" : Of(unchecked((int)(0x80070000u | ((uint)error & 0xFFFF))));
}
