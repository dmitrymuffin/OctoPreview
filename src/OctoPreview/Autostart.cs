using System;
using System.IO;
using Microsoft.Win32;
using OctoPreview.Diagnostics;

namespace OctoPreview;

/// <summary>Whether the program starts with Windows, and the switch for it.</summary>
public interface IAutostart
{
    /// <summary>True when Windows starts this copy at sign-in.</summary>
    bool On { get; }

    /// <summary>Turns it on or off. Throws when Windows would not have it.</summary>
    void Set(bool on);
}

/// <summary>
/// "Start with Windows" (owner, 28.12): this copy's line under the user's own
/// Run key - HKCU\Software\Microsoft\Windows\CurrentVersion\Run, value
/// "OctoPreview", the path of the exe in quotes. No rights are asked for and
/// nothing is put anywhere else.
///
/// The line itself is the setting; the settings file holds nothing about it.
/// So a file carried to another machine does not claim an autostart that is
/// not there, and a line that points at another copy (a zip unpacked somewhere
/// else, an older folder) reads as off here - turning it on makes it this one.
///
/// Windows has a switch of its own over the line: Task Manager's "Startup apps"
/// writes "disabled" beside it (Explorer\StartupApproved\Run) and leaves the
/// line where it is. Disabled there is off here, and turning it on here takes
/// that mark away - otherwise the switch would say on and nothing would start.
///
/// An installed copy is always at the same path (%LOCALAPPDATA%\OctoPreview\
/// current), so an update does not break the line; the uninstall takes it out
/// (<see cref="Remove"/>, from the installer's hook).
///
/// Started this way the program does what "On start" in the settings says -
/// its window, or the tray.
/// </summary>
public sealed class Autostart : IAutostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string Name = "OctoPreview";

    private readonly string _exe;

    /// <param name="exe">This copy's exe, as Windows is to start it.</param>
    public Autostart(string exe) => _exe = exe;

    /// <summary>The line for an exe: its path in quotes, so a folder with a space in its name is one argument.</summary>
    internal static string Command(string exe) => "\"" + exe + "\"";

    /// <summary>True when a Run line starts this very exe - quoted or not, whatever the case of the letters, with or without arguments after it.</summary>
    internal static bool PointsAt(string? line, string exe)
    {
        if (string.IsNullOrWhiteSpace(line) || exe.Length == 0) return false;
        var text = line.Trim();
        string path;
        if (text.StartsWith('"'))
        {
            var end = text.IndexOf('"', 1);
            if (end < 0) return false;
            path = text[1..end];
        }
        else
        {
            // Unquoted: the whole of it, or up to the arguments after ".exe".
            var at = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            path = at < 0 ? text : text[..(at + 4)];
        }

        try
        {
            return string.Equals(Path.GetFullPath(path), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception caught) when (caught is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>Task Manager's mark beside the line: an odd first byte is "disabled" (03, 07), an even one "enabled" (02, 06).</summary>
    internal static bool DisabledByWindows(byte[]? mark) => mark is { Length: > 0 } && (mark[0] & 1) == 1;

    public bool On
    {
        get
        {
            try
            {
                using var run = Registry.CurrentUser.OpenSubKey(RunKey);
                if (!PointsAt(run?.GetValue(Name) as string, _exe)) return false;
                using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
                return !DisabledByWindows(approved?.GetValue(Name) as byte[]);
            }
            catch (Exception caught)
            {
                ExceptionWatch.Caught(caught);
                return false;
            }
        }
    }

    public void Set(bool on)
    {
        using var run = Registry.CurrentUser.CreateSubKey(RunKey, writable: true)
                        ?? throw new InvalidOperationException("the Run key could not be opened");
        if (on)
        {
            run.SetValue(Name, Command(_exe), RegistryValueKind.String);
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
            approved?.DeleteValue(Name, throwOnMissingValue: false);
        }
        else
        {
            run.DeleteValue(Name, throwOnMissingValue: false);
        }
    }

    /// <summary>
    /// Takes the line out, whichever copy it points at: the uninstall's part.
    /// Quiet - an uninstall that could not do this is still an uninstall.
    /// </summary>
    public static void Remove()
    {
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            run?.DeleteValue(Name, throwOnMissingValue: false);
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
            approved?.DeleteValue(Name, throwOnMissingValue: false);
        }
        catch (Exception caught)
        {
            ExceptionWatch.Caught(caught);
        }
    }
}
