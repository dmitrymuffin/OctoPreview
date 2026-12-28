using System;
using System.IO;
using System.Threading;
using OctoPreview.Updates;
using Xunit;

namespace OctoPreview.Tests.Updates;

/// <summary>
/// The program's side of the installer with pages (owner 28.12: a folder to
/// choose, a progress bar, a shortcut and autostart to tick): which
/// uninstaller takes a copy off, the version on Windows' own list after an
/// update from inside the program, and the copy in the tray closing when the
/// uninstall asks. The installer itself is checked where it is built
/// (tools/installer-check.ps1).
/// </summary>
public sealed class SetupWizardTests
{
    /// <summary>A copy laid out as an installer leaves it; <paramref name="ours"/> for our own installer.</summary>
    private static (TempFolder Folder, string Exe) Installed(bool ours)
    {
        var folder = new TempFolder("octo-setup");
        Directory.CreateDirectory(folder.File("current"));
        var exe = Path.Combine(folder.File("current"), "OctoPreview.exe");
        File.WriteAllText(exe, "x");
        File.WriteAllText(folder.File("Update.exe"), "x");
        if (ours) File.WriteAllText(folder.File(Uninstall.OwnUninstaller), "x");
        return (folder, exe);
    }

    [Fact]
    public void ACopyFromOurInstallerGoesThroughItsUninstallerAndIsAskedNothingTwice()
    {
        var (folder, exe) = Installed(ours: true);
        using (folder)
        {
            var (path, arguments) = Uninstall.Uninstaller(exe);

            Assert.Equal(folder.File("unins000.exe"), path, ignoreCase: true);
            // The program asked already; the uninstaller shows its progress and no question.
            Assert.Equal("/SILENT", arguments);
        }
    }

    [Fact]
    public void ACopyFromTheFirstReleasesStillGoesThroughVelopack()
    {
        var (folder, exe) = Installed(ours: false);
        using (folder)
        {
            var (path, arguments) = Uninstall.Uninstaller(exe);

            Assert.Equal(folder.File("Update.exe"), path, ignoreCase: true);
            Assert.Equal("--uninstall", arguments);
        }
    }

    [Theory]
    [InlineData(@"C:\Games\OctoPreview\", "1.0.3-beta", true)]   // the installer writes the folder with a slash at the end
    [InlineData(@"c:\games\octopreview", "1.0.3-beta", true)]
    [InlineData(@"C:\Games\OctoPreview", "1.0.4-beta", false)]    // already says it
    [InlineData(@"D:\Other\OctoPreview", "1.0.3-beta", false)]    // the line is about another copy
    [InlineData(null, "1.0.3-beta", false)]
    [InlineData("", "1.0.3-beta", false)]
    public void TheVersionOnWindowsListIsCorrectedOnlyForTheCopyTheLineIsAbout(string? listedFolder, string listedVersion, bool stale)
    {
        Assert.Equal(stale, AppsEntry.Stale(listedFolder, listedVersion, @"C:\Games\OctoPreview", "1.0.4-beta"));
    }

    [Fact]
    public void ALineWithNoVersionAtAllIsGivenOne()
    {
        Assert.True(AppsEntry.Stale(@"C:\Games\OctoPreview", null, @"C:\Games\OctoPreview\", "1.0.4-beta"));
    }

    // ---- the copy in the tray and the uninstall -------------------------------------
    //
    // By names of the test's own: the real names are made from the settings'
    // path, and a test using them could ask the owner's running copy to close.

    private static (string Claim, string Door) Names()
    {
        var key = Guid.NewGuid().ToString("N");
        return ($@"Local\OctoPreviewTest.{key}", $@"Local\OctoPreviewTest.{key}.leave");
    }

    [Fact]
    public void WithNoCopyRunningThereIsNobodyToWaitFor()
    {
        var (claim, door) = Names();

        Assert.True(SingleInstance.AskToLeave(claim, door, TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void TheRunningCopyIsAskedAndWaitedFor()
    {
        var (claim, door) = Names();
        using var asked = new EventWaitHandle(false, EventResetMode.AutoReset, door);
        var running = new Mutex(false, claim);
        var heard = false;
        var copy = new Thread(() =>
        {
            heard = asked.WaitOne(TimeSpan.FromSeconds(10));
            Thread.Sleep(150);          // saving on the way out
            running.Dispose();
        });
        copy.Start();

        var gone = SingleInstance.AskToLeave(claim, door, TimeSpan.FromSeconds(10));
        copy.Join();

        Assert.True(heard);
        Assert.True(gone);
    }

    [Fact]
    public void ACopyThatDoesNotLeaveIsNotWaitedForForEver()
    {
        var (claim, door) = Names();
        using var asked = new EventWaitHandle(false, EventResetMode.AutoReset, door);
        using var running = new Mutex(false, claim);

        Assert.False(SingleInstance.AskToLeave(claim, door, TimeSpan.FromMilliseconds(300)));
    }

    [Fact]
    public void ACopyOlderThanTheRequestIsReportedAsStillThere()
    {
        var (claim, door) = Names();
        using var running = new Mutex(false, claim);

        Assert.False(SingleInstance.AskToLeave(claim, door, TimeSpan.FromSeconds(5)));
    }
}
