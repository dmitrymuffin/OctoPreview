using System;
using System.Diagnostics;
using System.IO;

namespace OctoPreview.Interop;

/// <summary>
/// Shows the player a file or a folder in Explorer. A tool that says "your
/// report is in %APPDATA%" has not helped anybody who does not know what that
/// means; opening the place does.
///
/// Neither call throws. Explorer failing to open is written to errors.log and
/// is never a reason to stop what the player was doing.
/// </summary>
internal static class Explorer
{
    /// <summary>Opens the folder a file is in, with that file selected - the one just written is the one under the cursor.</summary>
    public static void ShowFile(string path) => Open($"/select,\"{path}\"", path);

    /// <summary>Opens the folder a file lives in, without picking anything in it.</summary>
    public static void ShowFolderOf(string path) => ShowFolder(Path.GetDirectoryName(path) ?? path);

    public static void ShowFolder(string folder) => Open($"\"{folder}\"", folder);

    private static void Open(string arguments, string what)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = arguments,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            Diagnostics.Problems.ExplorerFailed.Report(what, ex);
        }
    }
}
