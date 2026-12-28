using System;
using System.IO;
using Microsoft.Win32;
using OctoPreview.Diagnostics;

namespace OctoPreview.Updates;

/// <summary>
/// The line for this copy in Windows' "Installed apps", written by our
/// installer (installer/OctoPreview.iss). An update from inside the program
/// replaces the program and nothing else, so the version on that line would
/// stay the one first installed. The program puts its own there at the start.
/// Only the copy the line is about does it: one unpacked elsewhere, or a
/// working build, leaves the line alone.
/// </summary>
internal static class AppsEntry
{
    /// <summary>The installer's AppId with the "_is1" Inno Setup adds.</summary>
    internal const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\OctoPreview_is1";

    /// <summary>True when the line is about the copy in <paramref name="root"/> and shows another version.</summary>
    internal static bool Stale(string? listedFolder, string? listedVersion, string root, string version) =>
        !string.IsNullOrWhiteSpace(listedFolder) &&
        string.Equals(Trimmed(listedFolder), Trimmed(root), StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(listedVersion, version, StringComparison.Ordinal);

    private static string Trimmed(string folder) => folder.Trim().TrimEnd('\\', '/');

    /// <summary>Puts <paramref name="version"/> on the line when the line is about the copy <paramref name="exe"/> runs from.</summary>
    public static void Keep(string? exe, string version)
    {
        try
        {
            if (string.IsNullOrEmpty(exe) || Path.GetDirectoryName(exe) is not { } current) return;
            var root = Path.GetFullPath(Path.Combine(current, ".."));

            using var line = Registry.CurrentUser.OpenSubKey(Key, writable: true);
            if (line is null) return;
            var listed = line.GetValue("DisplayVersion") as string;
            if (!Stale(line.GetValue("InstallLocation") as string, listed, root, version)) return;

            line.SetValue("DisplayVersion", version, RegistryValueKind.String);
            DevLog.Note("update", $"installed apps: version {listed} -> {version}");
        }
        catch (Exception caught) when (caught is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
            ExceptionWatch.Caught(caught);
        }
    }
}
