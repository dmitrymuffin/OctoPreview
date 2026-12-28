using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace OctoPreview.Diagnostics;

/// <summary>
/// The way back from a settings file the tool will not start with.
///
/// Holding Shift while the tool starts - or starting it with --safe - asks
/// first: start normally, start this once without any overlays or hotkeys, or
/// put the settings aside and start fresh. Without it, the answer to "it
/// crashes as soon as it starts" was to find a folder under AppData and delete
/// a file by hand.
///
/// Putting the settings aside moves the file, it does not delete it: the old
/// file stays beside the new one with the date in its name, and can be put
/// back - or sent - as it was.
/// </summary>
public static class SafeStart
{
    public const string Arg = "--safe";

    public enum Choice { Normal, NoOverlays, Fresh }

    /// <summary>True for a session started without overlays and hotkeys.</summary>
    public static bool Active { get; set; }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private const int VK_SHIFT = 0x10;

    /// <summary>Whether the player asked: Shift held as the tool comes up, or the argument given.</summary>
    public static bool Asked(string[] args) =>
        args.Contains(Arg, StringComparer.OrdinalIgnoreCase) || (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;

    /// <summary>
    /// Moves the settings file aside under a dated name, so the next read finds
    /// none and starts from defaults. Returns where it went, or null when there
    /// was nothing to move.
    /// </summary>
    public static string? PutAside(string path, DateTime now)
    {
        if (!File.Exists(path)) return null;

        var folder = Path.GetDirectoryName(path) ?? ".";
        var name = Path.GetFileNameWithoutExtension(path);
        var aside = Path.Combine(folder, $"{name}.put-aside-{now:yyyyMMdd-HHmmss}{Path.GetExtension(path)}");

        File.Move(path, aside);
        return aside;
    }

    /// <summary>
    /// The language the settings file asks for, read without loading it: the
    /// question is asked before the settings are, and a file the tool cannot
    /// load must still not turn the question into English. A file that does not
    /// say - or is not there, or does not read - gets the system's language.
    /// </summary>
    public static string LanguageIn(string path)
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            return json.RootElement.TryGetProperty("Language", out var language) && language.ValueKind == JsonValueKind.String
                ? language.GetString() ?? Localization.L.SystemCode()
                : Localization.L.SystemCode();
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            return Localization.L.SystemCode();
        }
    }
}
