using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using OctoPreview.Localization;

namespace OctoPreview.Diagnostics;

/// <summary>
/// A failure the player can meet, with a code that says which one.
///
/// The beta's rule (owner, 16.11): wherever something can fail, it fails with a
/// code. The player sees the code beside the message; errors.log and the dev log
/// get it with the detail - the file, the step, the Windows code of the
/// exception. A report that says "IMP-03" is the one place in the code and the
/// one line in the log, whatever language the message was in and however the
/// player retold it.
///
/// Every code lives in <see cref="Problems"/> and in docs/diagnostics.md; a test
/// holds the two together.
/// </summary>
public sealed record Problem(string Code, string What)
{
    /// <summary>
    /// Writes it down: into errors.log always, with the exception and its Windows
    /// code when there is one, and into the dev log on the same clock as what
    /// led up to it. Returns the code, for the caller to show.
    /// </summary>
    public string Report(string? detail = null, Exception? ex = null)
    {
        var line = detail is null ? $"{Code} {What}" : $"{Code} {What}: {detail}";
        if (ex is null) Fault.Note(Code + " " + What, detail ?? "");
        else Fault.Log(ex, line);
        DevLog.Note("problem", ex is null ? line : $"{line} [{ErrorCodes.Of(ex)} {ex.GetType().Name}: {ex.Message}]");
        return Code;
    }

    /// <summary>The player's words with the code after them: "Couldn't read the file (error IMP-02)".</summary>
    public string Tell(string message) => message + " " + L.T("ProblemCode", Code);

    private static readonly HashSet<string> Reported = new();

    /// <summary>
    /// <see cref="Report"/> the first time for this detail in a session, only the
    /// dev log after that: for what fails again and again - a picture with no
    /// network, a file that a page reads on every rebuild - where errors.log
    /// wants the first one, not a thousand.
    /// </summary>
    public string ReportOnce(string detail, Exception? ex = null)
    {
        bool first;
        lock (Reported) first = Reported.Add(Code + "|" + detail);
        if (first) return Report(detail, ex);
        DevLog.Note("problem", $"{Code} again: {detail}" + (ex is null ? "" : $" [{ErrorCodes.Of(ex)}]"));
        return Code;
    }

    /// <summary><see cref="Report"/> and <see cref="Tell"/> in one: written down, and the words to show.</summary>
    public string ReportAndTell(string message, string? detail = null, Exception? ex = null)
    {
        Report(detail, ex);
        return Tell(message);
    }
}

/// <summary>
/// Every problem the tool can name, by area. A code is never reused or
/// renumbered: a retired one stays retired, so an old report still means what it
/// meant. docs/diagnostics.md lists them with what to look at.
/// </summary>
public static class Problems
{
    // ---- APP: the process itself ------------------------------------------------------
    public static readonly Problem StartFailed      = new("APP-01", "the start failed");
    public static readonly Problem Unhandled        = new("APP-02", "an error nothing caught");
    public static readonly Problem Runaway          = new("APP-03", "the same error over and over - shut down");
    public static readonly Problem RenderLost       = new("APP-04", "the render thread is gone - restarted in software");
    public static readonly Problem RestartFailed    = new("APP-05", "the restart after a render failure did not start");
    public static readonly Problem Frozen           = new("APP-06", "the window stopped answering");
    public static readonly Problem DeskRestore      = new("APP-07", "things could not be put back after the screens or the session changed");

    // ---- CFG: the tool's own settings ---------------------------------------------------
    public static readonly Problem ConfigUnreadable = new("CFG-01", "the settings file does not read - put aside, started on defaults");
    public static readonly Problem ConfigNotSaved   = new("CFG-02", "the settings could not be saved");
    public static readonly Problem ResetFailed      = new("CFG-03", "the settings could not be reset");
    public static readonly Problem PutAsideFailed   = new("CFG-04", "safe start could not put the settings aside");
    public static readonly Problem ConfigNotPrepared = new("CFG-05", "the settings could not be turned into a file to save");
    public static readonly Problem ConfigFromNewer  = new("CFG-06", "the settings were written by a newer build - copied aside, kept but not used");
    public static readonly Problem ConfigRepaired   = new("CFG-07", "an old build saved the settings and dropped what it did not know - put back from the signed copy");
    public static readonly Problem ConfigFromCopy   = new("CFG-08", "the settings file could not be read - started on the signed copy of it");
    public static readonly Problem ConfigLeftAlone  = new("CFG-09", "the settings file is whole but cannot be used - started on defaults, and nothing is saved in this session");

    // ---- IMP: import from EVE-O / EVE-X Preview ----------------------------------------
    public static readonly Problem ImportUnknown    = new("IMP-01", "the file is neither EVE-O's nor EVE-X's settings");
    public static readonly Problem ImportUnreadable = new("IMP-02", "the file could not be opened");
    public static readonly Problem ImportBroken     = new("IMP-03", "the file is not valid JSON");
    public static readonly Problem ImportOdd        = new("IMP-04", "the file is laid out in a way the reader does not expect");
    public static readonly Problem ImportEmpty      = new("IMP-05", "the file holds no pilots and no groups");

    // ---- CST: client settings transfer ("Перенос настроек") ----------------------------
    public static readonly Problem TransferClients  = new("CST-01", "clients are running - nothing written");
    public static readonly Problem TransferSource   = new("CST-02", "the source file could not be read");
    public static readonly Problem TransferOutside  = new("CST-03", "a target is outside the EVE settings folder - refused");
    public static readonly Problem TransferBackup   = new("CST-04", "the backup copy could not be made - nothing written");
    public static readonly Problem TransferCopy     = new("CST-05", "a file could not be written - stopped part way");
    public static readonly Problem TransferNoBackup = new("CST-06", "the backup to go back to is gone");
    public static readonly Problem PackExport       = new("CST-07", "the settings could not be saved to a file");
    public static readonly Problem PackImport       = new("CST-08", "a settings file could not be taken in");
    public static readonly Problem SettingsFolder   = new("CST-09", "the EVE settings folder could not be read");
    public static readonly Problem NamesFromCcp     = new("CST-10", "EVE Online did not give the pilots' names");
    public static readonly Problem LayoutFailed     = new("CST-11", "the window layout could not be applied");
    public static readonly Problem BackupsFolder    = new("CST-12", "the folder of backup copies could not be made");
    public static readonly Problem SettingsList     = new("CST-13", "the game's settings could not be listed");
    public static readonly Problem TransferChat     = new("CST-14", "a pilot's chat windows could not be kept - nothing written");

    // ---- XFR: the settings carried to another computer -----------------------------------------
    public static readonly Problem SettingsExport   = new("XFR-01", "the settings could not be saved to a file");
    public static readonly Problem SettingsNotOurs  = new("XFR-02", "the file is not OctoPreview's settings, or does not read");
    public static readonly Problem SettingsApply    = new("XFR-03", "the settings from the file could not be put in place");

    // ---- ACC: accounts ----------------------------------------------------------------------
    public static readonly Problem AccountsScan     = new("ACC-01", "the accounts could not be learnt from the game's settings");

    // ---- HKY: keys and the mouse --------------------------------------------------------------
    public static readonly Problem KeyTaken         = new("HKY-01", "Windows refused a key - another program holds it");
    public static readonly Problem MouseHookDropped = new("HKY-02", "Windows dropped the mouse hook - it was put back");

    // ---- SND: sounds of notifications ---------------------------------------------------------
    public static readonly Problem SoundMissing     = new("SND-01", "a notification's sound file is not there - the system sound played instead");
    public static readonly Problem SoundFailed      = new("SND-02", "a notification's sound file could not be played");

    // ---- LOG, REP: the game's logs and the battle report --------------------------------------
    public static readonly Problem NoGameLogs       = new("LOG-01", "the game's log folder is not there - no notifications, no systems");
    public static readonly Problem ReportFailed     = new("REP-01", "the battle report could not be built");
    public static readonly Problem LogExport        = new("REP-02", "the logs of the period could not be saved to a file");
    public static readonly Problem LogSessions      = new("REP-03", "the logs could not be read into sessions and fights");
    public static readonly Problem LogCacheRead     = new("REP-04", "a day of the reports' cache could not be read - its logs are read again");
    public static readonly Problem LogCacheWrite    = new("REP-05", "a day of the reports' cache could not be written - its logs will be read again next time");

    // ---- SWI, PRV, CLI, WIN: windows, previews, clients ---------------------------------------
    public static readonly Problem SwitchTrace      = new("SWI-01", "a switch could not be followed up");
    public static readonly Problem PreviewAstray    = new("PRV-01", "a preview was out of its place and was put back");
    public static readonly Problem ClientNotClosed  = new("CLI-01", "a client could not be told to close");
    public static readonly Problem ExplorerFailed   = new("WIN-01", "Explorer did not open");
    public static readonly Problem AutostartFailed  = new("WIN-02", "Windows did not let the autostart be changed");

    // ---- IMG: portraits and icons from CCP's image server -------------------------------
    public static readonly Problem ImageNetwork     = new("IMG-01", "no network for a picture - asked again later");
    public static readonly Problem ImageServer      = new("IMG-02", "the image server answered with an error");
    public static readonly Problem ImageDisk        = new("IMG-03", "a picture could not be kept on disk");

    // ---- KIL: killmails from zKillboard, their names from CCP --------------------------
    public static readonly Problem KillsNetwork     = new("KIL-01", "no network, or zKillboard did not answer - the killmails kept so far are shown");
    public static readonly Problem KillsServer      = new("KIL-02", "zKillboard answered with an error");
    public static readonly Problem KillsUnreadable  = new("KIL-03", "zKillboard's answer could not be read");
    public static readonly Problem KillsKept        = new("KIL-04", "the file of kept killmails could not be read or written");
    public static readonly Problem KillsNames       = new("KIL-05", "EVE Online did not give the names for the killmails - numbers are shown");
    public static readonly Problem KillsTooMany     = new("KIL-06", "a pilot has more killmails in the period than the tool reads - the oldest are missing");
    public static readonly Problem KillStoryFailed  = new("KIL-07", "the logs around a killmail could not be read");
    public static readonly Problem KillStreamBlocked = new("KIL-08", "zKillboard told the live wall to stop asking for a while - it waits and goes on by itself");

    // ---- DIA, FBK: the diagnostics zip, the browser --------------------------------------
    public static readonly Problem BundleFailed     = new("DIA-01", "the diagnostics zip could not be made");
    public static readonly Problem PagingFilesUnread = new("DIA-02", "the page file settings could not be read - the memory warning measures against the current limit");
    public static readonly Problem BrowserFailed    = new("FBK-01", "Windows did not open the browser");

    // ---- UPD: updates from GitHub Releases, and the installer ------------------------------
    public static readonly Problem UpdateNetwork    = new("UPD-01", "no network, or GitHub did not answer - asked again later");
    public static readonly Problem UpdateServer     = new("UPD-02", "GitHub answered the update check with an error");
    public static readonly Problem UpdateUnreadable = new("UPD-03", "the list of releases could not be read");
    public static readonly Problem UpdateDownload   = new("UPD-04", "the update could not be downloaded");
    public static readonly Problem UpdateApply      = new("UPD-05", "the updater did not start - the program stays as it is");
    public static readonly Problem UpdatePage       = new("UPD-06", "the release page did not open in the browser");
    public static readonly Problem UpdateStartStep  = new("UPD-07", "the installer's part of the start failed - started without it");
    public static readonly Problem UninstallStart   = new("UPD-08", "the uninstaller did not start - the program stays");
    public static readonly Problem UninstallLeft    = new("UPD-09", "the uninstall could not remove some of the program's files");

    /// <summary>Every problem above, for the test that keeps the codes unique and documented.</summary>
    public static IReadOnlyList<Problem> All { get; } = typeof(Problems)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.FieldType == typeof(Problem))
        .Select(f => (Problem)f.GetValue(null)!)
        .ToList();
}
