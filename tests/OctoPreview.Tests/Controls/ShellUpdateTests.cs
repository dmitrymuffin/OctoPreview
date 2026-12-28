using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OctoPreview.Controls;
using OctoPreview.Localization;
using OctoPreview.Updates;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// The update button of the side menu (owner, 28.12): beside the settings,
/// there only while a newer version is on offer, and a press asks for the
/// update screen - it updates nothing by itself.
/// </summary>
public sealed class ShellUpdateTests
{
    private static readonly Found Next = new(ReleaseVersion.Parse("1.0.1-beta")!, Branding.RepoUrl + "/releases/tag/v1.0.1-beta");

    private static Shell Build(bool collapsed = false)
    {
        Shell.Motion = false;
        var shell = new Shell(new[]
        {
            new Shell.Section("previews", "\uE8A9", L.T("TabPreviews"), new TextBlock()),
            new Shell.Section("alerts", "\uEA8F", L.T("TabAlerts"), new TextBlock(), GroupStart: true, Tag: L.T("TagBeta")),
            new Shell.Section("logs", "\uE9F9", L.T("TabLogs"), new TextBlock(), Tag: L.T("TagBeta")),
            new Shell.Section("transfer", "\uE8C8", L.T("TabClientSettings"), new TextBlock(), Tag: L.T("TagBeta")),
            new Shell.Section("settings", "\uE713", L.T("TabGlobal"), new TextBlock(), Bottom: true),
        }, collapsed, _ => { }, new StatusLine());
        shell.Select("previews");
        return shell;
    }

    private static Button? Item(Shell shell) =>
        All<Button>(shell).SingleOrDefault(b => AutomationProperties.GetAutomationId(b) == "nav.update" && b.Visibility == Visibility.Visible);

    private static Shell.UpdateOffer? Offer(UpdateStage stage, bool skipped = false, int percent = 0) =>
        Shell.UpdateOffer.From(new UpdateState(stage, Next, CanInstall: true, At: DateTime.Now, Percent: percent), skipped);

    [Fact]
    public void TheMenuHasNoUpdateButtonUntilAVersionIsOut()
    {
        Sta.Run(() =>
        {
            var shell = Build();
            Assert.Null(Item(shell));
            Assert.Null(shell.UpdateShown);

            shell.ShowUpdate(Offer(UpdateStage.Available));
            var item = Item(shell);
            Assert.NotNull(item);
            Assert.Contains(L.T("UpdateMenu"), Texts(shell));
            Assert.Contains("1.0.1-beta", Texts(shell));
            Assert.Equal(L.T("UpdateMenuName", "1.0.1-beta"), AutomationProperties.GetName(item));

            shell.ShowUpdate(null);
            Assert.Null(Item(shell));
        });
    }

    [Fact]
    public void APressAsksForTheUpdateScreenAndOpensNoPage()
    {
        Sta.Run(() =>
        {
            var shell = Build();
            var asked = 0;
            shell.UpdateAsked += () => asked++;
            shell.ShowUpdate(Offer(UpdateStage.Available));

            Click(Item(shell)!);
            Assert.Equal(1, asked);
            Assert.Equal("previews", shell.Current);
        });
    }

    [Fact]
    public void WhileTheVersionIsOnItsWayInTheItemSaysHowFarAndTakesNoPress()
    {
        Sta.Run(() =>
        {
            var shell = Build();
            shell.ShowUpdate(Offer(UpdateStage.Downloading, percent: 45));

            var item = Item(shell)!;
            Assert.Contains(L.T("UpdateMenuDownloading"), Texts(shell));
            Assert.Contains("45%", Texts(shell));
            Assert.False(item.IsHitTestVisible);
            Assert.False(item.Focusable);

            shell.ShowUpdate(Offer(UpdateStage.Restarting));
            Assert.Contains(L.T("UpdateMenuInstalling"), Texts(shell));
            Assert.False(Item(shell)!.IsHitTestVisible);

            // It did not go in: on offer again, and pressed again.
            shell.ShowUpdate(Offer(UpdateStage.DownloadFailed));
            Assert.True(Item(shell)!.IsHitTestVisible);
            Assert.Contains(L.T("UpdateMenu"), Texts(shell));
        });
    }

    [Fact]
    public void TheStripAndTheMenuOverThePageHaveItToo()
    {
        Sta.Run(() =>
        {
            var shell = Build(collapsed: true);
            shell.ShowUpdate(Offer(UpdateStage.Available));
            Assert.True(shell.Strip);
            Assert.NotNull(Item(shell));
            Assert.DoesNotContain(L.T("UpdateMenu"), Texts(shell));      // the strip is icons only

            // The burger flips to the wide menu, built anew: the button is in it.
            shell.Toggle();
            shell.Toggle();
            Assert.NotNull(shell.UpdateShown);
        });
    }

    [Theory]
    [InlineData(UpdateStage.Off)]
    [InlineData(UpdateStage.Waiting)]
    [InlineData(UpdateStage.Checking)]
    [InlineData(UpdateStage.Latest)]
    [InlineData(UpdateStage.CheckFailed)]
    public void NothingIsOfferedWhileNoVersionIsOut(UpdateStage stage)
    {
        Assert.Null(Shell.UpdateOffer.From(new UpdateState(stage), skipped: false));
        // A look under way with a version found earlier is still no offer of its own.
        if (stage is UpdateStage.Checking or UpdateStage.Latest)
            Assert.Null(Shell.UpdateOffer.From(new UpdateState(stage, Next), skipped: false));
    }

    [Fact]
    public void ASkippedVersionIsNotOfferedInTheMenuButItsDownloadStillShows()
    {
        Assert.Null(Offer(UpdateStage.Available, skipped: true));
        Assert.Null(Offer(UpdateStage.DownloadFailed, skipped: true));

        // Asked for from Settings all the same: the menu says how far it is.
        var going = Offer(UpdateStage.Downloading, skipped: true, percent: 10);
        Assert.NotNull(going);
        Assert.True(going!.Busy);
    }

    [Fact]
    public void TheCheckIsMadeEveryQuarterOfAnHour()
    {
        // Owner, 28.12. GitHub gives an address without a login 60 requests an hour.
        Assert.Equal(TimeSpan.FromMinutes(15), MainWindow.UpdateLookEvery);
    }

    /// <summary>OCTOPREVIEW_SHOT_UPDATE gets the menu with the button, wide and as the strip, as pictures.</summary>
    [Fact]
    public void Pictures()
    {
        if (PictureWanted("OCTOPREVIEW_SHOT_UPDATE") is not { } folder) return;
        Sta.Run(() =>
        {
            System.IO.Directory.CreateDirectory(folder);
            var language = L.Current;
            L.Current = Language.Russian;
            try
            {
                var wide = Build();
                wide.ShowUpdate(Offer(UpdateStage.Available));
                Picture(wide, System.IO.Path.Combine(folder, "1-wide.png"), 1100, 460);

                var going = Build();
                going.ShowUpdate(Offer(UpdateStage.Downloading, percent: 45));
                Picture(going, System.IO.Path.Combine(folder, "2-downloading.png"), 1100, 460);

                var strip = Build(collapsed: true);
                strip.ShowUpdate(Offer(UpdateStage.Available));
                Picture(strip, System.IO.Path.Combine(folder, "3-strip.png"), 1100, 460);
            }
            finally { L.Current = language; }
        });
    }
}
