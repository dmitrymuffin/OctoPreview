using System;
using System.IO;
using System.Linq;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Localization;
using OctoPreview.Logs;
using OctoPreview.Updates;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Updates;

/// <summary>
/// Taking the program off the computer (owner 28.12): what the program wrote
/// for itself goes with it, always; the player's settings go only on a yes,
/// and a question nobody answered is a no. Nothing but known names is touched.
/// </summary>
public sealed class UninstallTests
{
    /// <summary>The program's folder as a year of use leaves it, and a file of somebody else's in it.</summary>
    private static TempFolder Lived(bool stranger = true)
    {
        var folder = new TempFolder("octo-uninstall");
        foreach (var file in new[] { "config.json", "config.signed.json", "config.before-build177.json", "config.old1.json",
                                     "dev.log", "dev.log.old", "errors.log", "boot.log", "switches.log", "killmails.json" })
            File.WriteAllText(folder.File(file), "x");
        foreach (var inner in new[] { "logcache", "portraits", "icons", "history", "sounds", "eve-settings-backups", "eve-settings-packs" })
        {
            Directory.CreateDirectory(folder.File(inner));
            File.WriteAllText(Path.Combine(folder.File(inner), "one.bin"), "x");
        }
        if (stranger) File.WriteAllText(folder.File("notes.txt"), "mine");
        return folder;
    }

    private static string[] Names(TempFolder folder) =>
        Directory.GetFileSystemEntries(folder.Path).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray()!;

    [Fact]
    public void WithTheSettingsKeptOnlyTheProgramsOwnFilesGo()
    {
        using var folder = Lived();

        var left = Uninstall.Clean(folder.Path, settingsToo: false);

        Assert.Empty(left);
        Assert.Equal(new[] { "config.before-build177.json", "config.json", "config.old1.json", "config.signed.json",
                             "eve-settings-backups", "eve-settings-packs", "notes.txt", "sounds" }, Names(folder));
        // Kept means untouched: what was in the folders is still in them.
        Assert.True(File.Exists(Path.Combine(folder.File("sounds"), "one.bin")));
    }

    [Fact]
    public void WithTheSettingsToEverythingOfOursGoesAndAStrangersFileStays()
    {
        using var folder = Lived();

        var left = Uninstall.Clean(folder.Path, settingsToo: true);

        Assert.Empty(left);
        Assert.Equal(new[] { "notes.txt" }, Names(folder));
    }

    [Fact]
    public void AFolderWithNothingLeftInItGoesToo()
    {
        using var folder = Lived(stranger: false);

        Uninstall.Clean(folder.Path, settingsToo: true);

        Assert.False(Directory.Exists(folder.Path));
    }

    [Fact]
    public void AFileHeldOpenIsLeftAndNamedAndTheRestStillGoes()
    {
        using var folder = Lived();
        using (File.Open(folder.File("dev.log"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var left = Uninstall.Clean(folder.Path, settingsToo: false);

            Assert.Equal(new[] { "dev.log" }, left);
            Assert.False(File.Exists(folder.File("errors.log")));
            Assert.False(Directory.Exists(folder.File("logcache")));
        }
    }

    [Fact]
    public void AFolderThatIsNotThereIsNothingToClean()
    {
        var gone = Path.Combine(Path.GetTempPath(), "octo-uninstall-none-" + Guid.NewGuid().ToString("N")[..8]);
        Assert.Empty(Uninstall.Clean(gone, settingsToo: true));
    }

    // ---- the installer's call ---------------------------------------------------------

    /// <summary>An installed copy's place on disk: root\current\OctoPreview.exe.</summary>
    private static string Exe(TempFolder root)
    {
        Directory.CreateDirectory(root.File("current"));
        return Path.Combine(root.File("current"), "OctoPreview.exe");
    }

    [Fact]
    public void TheAnswerGivenInTheProgramIsUsedAndNothingIsAskedAgain()
    {
        using var root = new TempFolder("octo-uninstall-root");
        var exe = Exe(root);

        foreach (var settingsToo in new[] { false, true })
        {
            using var folder = Lived(stranger: true);
            Uninstall.Remember(exe, settingsToo);
            var asked = 0;

            Uninstall.Clear(exe, folder.Path, ownFolder: false, _ => { asked++; return !settingsToo; });

            Assert.Equal(0, asked);
            Assert.Equal(!settingsToo, File.Exists(folder.File("config.json")));
            Assert.False(File.Exists(folder.File("dev.log")));
        }
    }

    [Fact]
    public void StartedFromWindowsTheQuestionIsAskedThereAndItsAnswerHolds()
    {
        using var root = new TempFolder("octo-uninstall-root");
        var exe = Exe(root);

        using (var kept = Lived())
        {
            string? askedAbout = null;
            Uninstall.Clear(exe, kept.Path, ownFolder: false, folder => { askedAbout = folder; return false; });
            Assert.Equal(kept.Path, askedAbout);
            Assert.True(File.Exists(kept.File("config.json")));
        }
        using (var gone = Lived())
        {
            Uninstall.Clear(exe, gone.Path, ownFolder: false, _ => true);
            Assert.False(File.Exists(gone.File("config.json")));
        }
    }

    [Fact]
    public void ACopyOnSettingsOfItsOwnHasItsFolderLeftAsItIs()
    {
        using var root = new TempFolder("octo-uninstall-root");
        using var folder = Lived();
        var before = Names(folder);
        Uninstall.Remember(Exe(root), settingsToo: true);

        Uninstall.Clear(Exe(root), folder.Path, ownFolder: true, _ => throw new InvalidOperationException("nothing is asked of a bench"));

        Assert.Equal(before, Names(folder));
    }

    [Fact]
    public void AnAnswerThatDoesNotReadIsNoAnswer()
    {
        using var root = new TempFolder("octo-uninstall-root");
        var exe = Exe(root);
        Assert.Null(Uninstall.Remembered(exe));

        File.WriteAllText(Uninstall.AnswerPath(exe)!, "whatever");
        Assert.Null(Uninstall.Remembered(exe));

        Uninstall.Remember(exe, settingsToo: false);
        Assert.False(Uninstall.Remembered(exe));
        // Beside the program, one folder up from the exe: it goes with the program.
        Assert.Equal(root.Path, Path.GetDirectoryName(Uninstall.AnswerPath(exe)));
    }

    [Fact]
    public void ACopyThatWasNotInstalledStartsNoUninstallAndLeavesNoAnswer()
    {
        using var root = new TempFolder("octo-uninstall-root");
        var exe = Exe(root);   // no sq.version, no Update.exe: a zip copy

        Assert.False(Uninstall.Start(exe, settingsToo: true));
        Assert.Null(Uninstall.Remembered(exe));
    }

    [Fact]
    public void TheQuestionWaitsLessThanTheInstallerGivesIt() =>
        // The installer ends its call at thirty seconds; the box must have answered "No" by then.
        Assert.InRange(Uninstall.AskFor, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(28));

    // ---- the button --------------------------------------------------------------------

    [Fact]
    public void OnlyAnInstalledCopyHasTheButtonAndItOnlyAsks() => Sta.Run(() =>
    {
        using var logs = new TempFolder("octo-uninstall-page");
        var zipCopy = new GlobalPanel(new AppConfig(), LogFolders.Resolve(logs.Path), () => { });
        Assert.False(Has<System.Windows.Controls.Button>(zipCopy, "settings.uninstall"));

        var installed = new GlobalPanel(new AppConfig(), LogFolders.Resolve(logs.Path), () => { }, autostart: null, installed: true);
        var asked = 0;
        installed.UninstallRequested += () => asked++;
        var button = ById<System.Windows.Controls.Button>(installed, "settings.uninstall");
        Assert.Equal(L.T("UninstallButton"), button.Content);

        Click(button);
        Assert.Equal(1, asked);
    });
}
