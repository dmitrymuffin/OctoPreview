using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace OctoPreview.Import;

/// <summary>
/// One of the two tools a setup can be brought from, and where its settings
/// file is likely to lie. Both keep one .json beside their program, wherever
/// the player unpacked it - so the best guess is the folder of the tool while
/// it runs, and Downloads when it does not.
/// </summary>
public sealed record ForeignTool(string Name, string File, string Process)
{
    public static readonly ForeignTool EveO = new("EVE-O Preview", "EVE-O Preview.json", "EVE-O Preview");
    public static readonly ForeignTool EveX = new("EVE-X Preview", "EVE-X-Preview.json", "EVE-X-Preview");

    /// <summary>
    /// Where to open the one file choice for both tools: at the settings file
    /// of whichever runs, else in the folder of one that runs, else Downloads.
    /// </summary>
    public static (string Folder, string? Found) WhereAny()
    {
        var places = new[] { EveO.Where(), EveX.Where() };
        foreach (var place in places)
            if (place.Found is not null) return place;
        foreach (var place in places)
            if (!place.Folder.Equals(Downloads, StringComparison.OrdinalIgnoreCase)) return place;
        return (Downloads, null);
    }

    private static string Downloads => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    /// <summary>
    /// The folder to open the file choice in, and the file itself when it is
    /// there. Only looked at, never opened here; a tool that does not run, or
    /// whose folder Windows will not name, is simply not found.
    /// </summary>
    public (string Folder, string? Found) Where()
    {
        foreach (var process in System.Diagnostics.Process.GetProcessesByName(Process))
        {
            using (process)
            {
                try
                {
                    if (Path.GetDirectoryName(process.MainModule?.FileName) is not { Length: > 0 } folder) continue;
                    var file = Path.Combine(folder, File);
                    Diagnostics.DevLog.Note("import", $"{Name} runs from {folder}; settings file {(System.IO.File.Exists(file) ? "there" : "not there")}");
                    return (folder, System.IO.File.Exists(file) ? file : null);
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    Diagnostics.DevLog.Note("import", $"{Name} runs, its folder is not ours to see: {ex.Message}");
                }
            }
        }

        return (Downloads, null);
    }
}
