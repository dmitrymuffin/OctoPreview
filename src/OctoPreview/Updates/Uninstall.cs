using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using OctoPreview.Config;
using OctoPreview.Diagnostics;
using OctoPreview.Interop;
using OctoPreview.Localization;

namespace OctoPreview.Updates;

/// <summary>
/// Taking the program off the computer (owner 28.12: "удаление вменяемое ...
/// При удалении нужен вопрос, удалить ли настройки окон и групп. Если выбрано,
/// вообще не затираем настройки, но полностью удаляем софтинку").
///
/// The installer (Velopack) removes what it put in: the program's folder under
/// %LOCALAPPDATA%, the shortcuts and its line in Windows' list of programs.
/// Everything the program wrote for itself lies elsewhere - %APPDATA%\OctoPreview -
/// and the installer does not know of it. That folder holds two kinds of things:
///
/// - the program's own, which it makes again: logs, the cache of the game's
///   logs, portraits, icons, killmails. Removed with the program, always;
/// - the player's: the settings and every copy of them, their own sounds, the
///   backups and sets of the game's settings. Removed only on a yes.
///
/// Settings kept stay where they are, so a new install starts on them with
/// nothing to do. Only known names are touched: the folder is never emptied
/// blind. A copy run against a settings file of its own (OCTOPREVIEW_CONFIG)
/// is a test bench, and nothing of its folder is touched at all.
///
/// Two ways in. The button in the app's settings asks first - remove? the
/// settings too? - leaves the answer beside the program and starts the
/// installer's uninstall. Windows' own list of programs starts the uninstall
/// with nothing asked; then the question about the settings is asked here, in
/// the installer's call (<see cref="Run"/>), by a system box that takes "No"
/// by itself after <see cref="AskFor"/>: the installer gives that call thirty
/// seconds and ends it, and what must not happen then is settings deleted by
/// a question nobody answered.
/// </summary>
public static class Uninstall
{
    /// <summary>The program's own files in its folder: made again by the next start.</summary>
    internal static readonly string[] OwnFiles = { "*.log", "*.log.old", "killmails.json" };
    internal static readonly string[] OwnFolders = { "logcache", "portraits", "icons", "history", "index" };

    /// <summary>The player's: the settings and their copies, own sounds, backups and sets of the game's settings.</summary>
    internal static readonly string[] SettingsFiles = { "config*" };
    internal static readonly string[] SettingsFolders = { "sounds", "eve-settings-backups", "eve-settings-packs" };

    /// <summary>How long the question waits before it answers "No" for the player. The installer ends the call at thirty seconds.</summary>
    public static readonly TimeSpan AskFor = TimeSpan.FromSeconds(25);

    private const string AnswerFile = "uninstall-answer";

    /// <summary>
    /// Removes the program's own files from its folder, and the player's too
    /// when asked. Returns what could not be removed - a file held open - which
    /// is left where it is; an empty folder afterwards goes as well.
    /// </summary>
    public static IReadOnlyList<string> Clean(string folder, bool settingsToo)
    {
        var left = new List<string>();
        if (!Directory.Exists(folder)) return left;

        var files = new List<string>(OwnFiles);
        var folders = new List<string>(OwnFolders);
        if (settingsToo)
        {
            files.AddRange(SettingsFiles);
            folders.AddRange(SettingsFolders);
        }

        foreach (var pattern in files)
            foreach (var file in Directory.GetFiles(folder, pattern))
                Try(() => File.Delete(file), file, left);
        foreach (var name in folders)
        {
            var inner = Path.Combine(folder, name);
            if (Directory.Exists(inner)) Try(() => Directory.Delete(inner, recursive: true), inner, left);
        }

        // Nothing of anyone's left in it: the folder goes too. Anything else in
        // it is not ours to judge, and it stays with the folder.
        if (Directory.GetFileSystemEntries(folder).Length == 0) Try(() => Directory.Delete(folder), folder, left);
        return left;
    }

    private static void Try(Action remove, string what, List<string> left)
    {
        try { remove(); }
        catch (Exception caught) when (caught is IOException or UnauthorizedAccessException)
        {
            ExceptionWatch.Caught(caught);
            left.Add(Path.GetFileName(what));
        }
    }

    // ---- the answer given in the program ----------------------------------------------

    /// <summary>Where the answer waits for the installer's call: beside the program, so it goes with it.</summary>
    internal static string? AnswerPath(string? exe)
    {
        if (string.IsNullOrEmpty(exe) || Path.GetDirectoryName(exe) is not { Length: > 0 } current) return null;
        return Path.GetDirectoryName(current) is { Length: > 0 } root ? Path.Combine(root, AnswerFile) : null;
    }

    /// <summary>Leaves the player's answer for the installer's call.</summary>
    public static void Remember(string? exe, bool settingsToo)
    {
        if (AnswerPath(exe) is { } path) File.WriteAllText(path, settingsToo ? "all" : "keep");
    }

    /// <summary>The answer left by the program: true for "the settings too", false for "keep", null when nothing was asked there.</summary>
    internal static bool? Remembered(string? exe)
    {
        try
        {
            if (AnswerPath(exe) is not { } path || !File.Exists(path)) return null;
            return File.ReadAllText(path).Trim() switch { "all" => true, "keep" => false, _ => null };
        }
        catch (Exception caught) when (caught is IOException or UnauthorizedAccessException)
        {
            ExceptionWatch.Caught(caught);
            return null;
        }
    }

    /// <summary>
    /// Starts the installer's uninstall for the copy this program runs from,
    /// with the answer left for it. The caller closes the program. False, and
    /// the answer taken back, when the uninstaller did not start.
    /// </summary>
    public static bool Start(string? exe, bool settingsToo)
    {
        try
        {
            if (!InstalledUpdates.LooksInstalled(exe)) throw new FileNotFoundException("this copy was not installed");
            var (uninstaller, arguments) = Uninstaller(exe!);
            Remember(exe, settingsToo);
            Process.Start(new ProcessStartInfo(uninstaller, arguments) { UseShellExecute = false })?.Dispose();
            DevLog.Note("uninstall", $"started {uninstaller} {arguments}; settings {(settingsToo ? "go too" : "stay")}");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Problems.UninstallStart.Report(exe, ex);
            try { if (AnswerPath(exe) is { } path) File.Delete(path); }
            catch (Exception caught) when (caught is IOException or UnauthorizedAccessException) { ExceptionWatch.Caught(caught); }
            return false;
        }
    }

    /// <summary>The name our installer gives its uninstaller, beside Update.exe.</summary>
    internal const string OwnUninstaller = "unins000.exe";

    /// <summary>
    /// What takes this copy off. A copy put there by our installer
    /// (installer/OctoPreview.iss) has that installer's uninstaller beside
    /// Update.exe, and it is the one Windows lists; the questions were asked
    /// in the program, so it is told to ask none and shows only its progress.
    /// A copy from the first three releases was put there by Velopack's own
    /// setup and goes through Update.exe.
    /// </summary>
    internal static (string Path, string Arguments) Uninstaller(string exe)
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(exe)!, ".."));
        var own = Path.Combine(root, OwnUninstaller);
        return File.Exists(own) ? (own, "/SILENT") : (Path.Combine(root, "Update.exe"), "--uninstall");
    }

    // ---- the installer's call ---------------------------------------------------------

    /// <summary>How long the uninstall waits for the copy in the tray to save and close.</summary>
    private static readonly TimeSpan LeaveFor = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The uninstall's part, run by the installer before it removes the
    /// program: the copy in the tray closed, "Start with Windows" off, then
    /// the program's folder cleaned - with the settings when the player said
    /// so, in the program or in the uninstaller.
    /// </summary>
    public static void Run()
    {
        // First: a copy still running would write its settings back on its
        // way out, into the folder cleared below, and holds the exe that is
        // about to be removed.
        SingleInstance.AskRunningToLeave(LeaveFor);
        Autostart.Remove();
        Clear(Environment.ProcessPath, Storage.Folder, Storage.IsOwn, AskHere);
    }

    /// <summary>The folder's part of <see cref="Run"/>, apart from the registry and the system box, for a test.</summary>
    internal static void Clear(string? exe, string folder, bool ownFolder, Func<string, bool> ask)
    {
        // A copy on a settings file of its own: its folder is somebody's bench.
        if (ownFolder)
        {
            DevLog.Note("uninstall", $"{folder} is a folder of this copy's own - left as it is");
            return;
        }

        var settingsToo = Remembered(exe) ?? ask(folder);
        var left = Clean(folder, settingsToo);

        // Said after the cleaning, so that it is there to read: a clean
        // uninstall leaves no log to say it in, and needs none.
        if (left.Count > 0) Problems.UninstallLeft.Report($"{folder}: {string.Join(", ", left)}; settings {(settingsToo ? "asked to go" : "kept")}");
    }

    /// <summary>The question about the settings, in the language the program was in. No answer in time is "No".</summary>
    private static bool AskHere(string folder)
    {
        try
        {
            L.Current = L.Parse(SafeStart.LanguageIn(Path.Combine(folder, "config.json")));
            const uint yesNo = 0x04, question = 0x20, secondIsDefault = 0x100, foreground = 0x10000, topmost = 0x40000;
            const int yes = 6;
            return NativeMethods.MessageBoxTimeout(IntPtr.Zero, L.T("UninstallSettingsAsk"), L.T("UninstallTitle"),
                yesNo | question | secondIsDefault | foreground | topmost, 0, (uint)AskFor.TotalMilliseconds) == yes;
        }
        catch (Exception caught)
        {
            // Whatever went wrong with asking, the settings are not the price.
            ExceptionWatch.Caught(caught);
            return false;
        }
    }
}
