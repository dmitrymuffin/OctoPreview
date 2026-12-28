using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OctoPreview.Controls;
using OctoPreview.Localization;
using OctoPreview.Updates;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// The update screen: three answers that say what they do - and what "update"
/// does depends on the copy - the download's progress on the screen, the X as
/// an answer, and the crab walking to and fro under the buttons.
/// </summary>
public sealed class UpdateWindowTests
{
    private static readonly Found Next = new(ReleaseVersion.Parse("1.0.1-beta")!, Branding.RepoUrl + "/releases/tag/1.0.1-beta");

    private static UpdateWindow Screen(UpdateMoment moment, bool canInstall) => new(Next, moment, canInstall, "1.0.0-beta");

    /// <summary>Shown where nobody sees it, and never given the keyboard: a test does not take the player's screen.</summary>
    private static void OffScreen(UpdateWindow screen)
    {
        screen.WindowStartupLocation = WindowStartupLocation.Manual;
        screen.Left = -20000;
        screen.Top = -20000;
        screen.ShowActivated = false;
        screen.ShowInTaskbar = false;
        screen.Show();
    }

    /// <summary>The screen's words. (Page.Texts asks whether they are on screen, and a window never shown is not.)</summary>
    private static List<string> Words(UpdateWindow screen) => All<TextBlock>((DependencyObject)screen.Content).Select(t => t.Text).ToList();

    private static string[] Said(UpdateWindow screen) => screen.Buttons.Select(b => b.Text).ToArray();

    private static UpdateChoice[] Choices(UpdateWindow screen) => screen.Buttons.Select(b => b.Choice).ToArray();

    [Fact]
    public void AtTheStartAnInstalledCopyUpdatesAndRestarts()
    {
        Sta.Run(() =>
        {
            var screen = Screen(UpdateMoment.Launch, canInstall: true);
            Assert.Equal(new[] { UpdateChoice.UpdateNow, UpdateChoice.AskOnClose, UpdateChoice.Skip }, Choices(screen));
            Assert.Equal(new[] { L.T("UpdateNowRestart"), L.T("UpdateAskOnClose"), L.T("UpdateSkip") }, Said(screen));
            var texts = Words(screen);
            Assert.Contains(L.T("UpdateScreenHeading", "1.0.1-beta"), texts);
            Assert.Contains(L.T("UpdateScreenLaunch", "1.0.0-beta"), texts);
            screen.Finish();
        });
    }

    [Fact]
    public void AtTheStartAZipCopySaysItOpensThePage()
    {
        Sta.Run(() =>
        {
            var screen = Screen(UpdateMoment.Launch, canInstall: false);
            Assert.Equal(new[] { UpdateChoice.UpdateNow, UpdateChoice.AskOnClose, UpdateChoice.Skip }, Choices(screen));
            Assert.Equal(new[] { L.T("UpdateOpenPage"), L.T("UpdateAskOnClose"), L.T("UpdateSkip") }, Said(screen));
            Assert.Contains(L.T("UpdateScreenLaunchZip", "1.0.0-beta"), Words(screen));
            screen.Finish();
        });
    }

    [Fact]
    public void OnTheWayOutEveryAnswerCloses()
    {
        Sta.Run(() =>
        {
            var installed = Screen(UpdateMoment.Exit, canInstall: true);
            Assert.Equal(new[] { UpdateChoice.UpdateAndClose, UpdateChoice.JustClose, UpdateChoice.Skip }, Choices(installed));
            Assert.Equal(new[] { L.T("UpdateAndClose"), L.T("UpdateJustClose"), L.T("UpdateSkipAndClose") }, Said(installed));
            Assert.Contains(L.T("UpdateScreenExit"), Words(installed));
            installed.Finish();

            var zip = Screen(UpdateMoment.Exit, canInstall: false);
            Assert.Equal(new[] { L.T("UpdatePageAndClose"), L.T("UpdateJustClose"), L.T("UpdateSkipAndClose") }, Said(zip));
            Assert.Contains(L.T("UpdateScreenExitZip"), Words(zip));
            zip.Finish();
        });
    }

    [Fact]
    public void AButtonReportsItsAnswerAndTheScreenWaitsToBeClosed()
    {
        Sta.Run(() =>
        {
            var screen = Screen(UpdateMoment.Launch, canInstall: true);
            var chosen = new List<UpdateChoice>();
            screen.Chosen += chosen.Add;

            Click(ById<Button>((DependencyObject)screen.Content, "updatescreen.ask"));
            Click(ById<Button>((DependencyObject)screen.Content, "updatescreen.skip"));

            Assert.Equal(new[] { UpdateChoice.AskOnClose, UpdateChoice.Skip }, chosen);
            screen.Finish();
            Assert.Equal(2, chosen.Count);
        });
    }

    [Fact]
    public void TheXIsNotNowAtTheStartAndCloseOnTheWayOut()
    {
        Sta.Run(() =>
        {
            foreach (var (moment, answer) in new[] { (UpdateMoment.Launch, UpdateChoice.NotNow), (UpdateMoment.Exit, UpdateChoice.JustClose) })
            {
                var screen = Screen(moment, canInstall: true);
                var chosen = new List<UpdateChoice>();
                screen.Chosen += chosen.Add;
                OffScreen(screen);
                screen.Close();
                Assert.Equal(new[] { answer }, chosen);
            }
        });
    }

    [Fact]
    public void TheDownloadShowsOnTheScreenAndAFailureGivesTheButtonsBack()
    {
        Sta.Run(() =>
        {
            var screen = Screen(UpdateMoment.Launch, canInstall: true);

            screen.ShowState(new UpdateState(UpdateStage.Downloading, Next, true, Percent: 42));
            Assert.Equal(L.T("UpdateDownloading", "1.0.1-beta", 42), screen.Said);
            Assert.All(screen.Buttons, b => Assert.False(b.Enabled));

            screen.ShowState(new UpdateState(UpdateStage.Restarting, Next, true, Restarts: false));
            Assert.Equal(L.T("UpdateClosing", "1.0.1-beta"), screen.Said);

            screen.ShowState(new UpdateState(UpdateStage.DownloadFailed, Next, true, Code: "UPD-04"));
            Assert.Equal(L.T("UpdateDownloadFailed", "1.0.1-beta") + " " + L.T("ProblemCode", "UPD-04"), screen.Said);
            Assert.All(screen.Buttons, b => Assert.True(b.Enabled));
            screen.Finish();
        });
    }

    [Fact]
    public void TheXDoesNothingWhileTheBuildIsOnItsWay()
    {
        Sta.Run(() =>
        {
            var screen = Screen(UpdateMoment.Launch, canInstall: true);
            var chosen = new List<UpdateChoice>();
            screen.Chosen += chosen.Add;
            OffScreen(screen);
            screen.ShowState(new UpdateState(UpdateStage.Restarting, Next, true, Percent: 100));

            screen.Close();
            Assert.True(screen.IsVisible);
            Assert.Empty(chosen);

            screen.Finish();
            Assert.False(screen.IsVisible);
            Assert.Empty(chosen);
        });
    }

    [Fact]
    public void TheXWhileDownloadingIsStillAnAnswer()
    {
        // A connection that stalled left this screen with no button and no X.
        // The X is what it always is - not now, or just close - and whoever
        // hears the answer stops the download.
        Sta.Run(() =>
        {
            foreach (var (moment, answer) in new[] { (UpdateMoment.Launch, UpdateChoice.NotNow), (UpdateMoment.Exit, UpdateChoice.JustClose) })
            {
                var screen = Screen(moment, canInstall: true);
                var chosen = new List<UpdateChoice>();
                screen.Chosen += chosen.Add;
                OffScreen(screen);
                screen.ShowState(new UpdateState(UpdateStage.Downloading, Next, true, Percent: 10));
                Assert.All(screen.Buttons, b => Assert.False(b.Enabled));

                screen.Close();
                Assert.False(screen.IsVisible);
                Assert.Equal(new[] { answer }, chosen);
            }
        });
    }

    [Fact]
    public void TheCrabWalksToTheEndRestsAndComesBack()
    {
        Sta.Run(() =>
        {
            var screen = Screen(UpdateMoment.Launch, canInstall: true);
            var crab = screen.Crab;
            var start = crab.X;
            Assert.Equal(1, crab.Heading);

            crab.Step();
            Assert.Equal(start + 1, crab.X);

            // To the right-hand end, then a rest without moving, then back.
            var guard = 0;
            while (crab.Heading == 1 && guard++ < 1000) crab.Step();
            Assert.Equal(-1, crab.Heading);
            var end = crab.X;
            Assert.Equal((int)(crab.Width / CrabStrip.Dot) - CrabSprite.Width, end);

            crab.Step();
            Assert.Equal(end - 1, crab.X);
            screen.Finish();
            Assert.False(crab.Walking);
        });
    }

    [Fact]
    public void TheCrabsClockRunsOnlyWhileTheScreenIsUp()
    {
        Sta.Run(() =>
        {
            var motion = Shell.Motion;
            Shell.Motion = true;
            try
            {
                var screen = Screen(UpdateMoment.Launch, canInstall: true);
                Assert.False(screen.Crab.Walking);
                OffScreen(screen);
                Assert.True(screen.Crab.Walking);
                screen.Finish();
                Assert.False(screen.Crab.Walking);
            }
            finally { Shell.Motion = motion; }
        });
    }

    /// <summary>
    /// Pictures of the screen for an eye: OCTOPREVIEW_SHOT_UPDATE_SCREEN names a
    /// folder, and the start (installed and zip, English and Russian), the way
    /// out, a download, and the crab a few steps on are drawn into it.
    /// </summary>
    [Fact]
    public void Pictures()
    {
        var folder = PictureWanted("OCTOPREVIEW_SHOT_UPDATE_SCREEN");
        if (folder is null) return;
        Directory.CreateDirectory(folder);

        Sta.Run(() =>
        {
            var language = L.Current;
            try
            {
                foreach (var tongue in new[] { "en", "ru" })
                {
                    L.Current = L.Parse(tongue);

                    var launch = Screen(UpdateMoment.Launch, canInstall: true);
                    Draw(launch, Path.Combine(folder, $"launch-installed-{tongue}-a.png"));
                    for (var i = 0; i < 24; i++) launch.Crab.Step();
                    Draw(launch, Path.Combine(folder, $"launch-installed-{tongue}-b.png"));
                    launch.ShowState(new UpdateState(UpdateStage.Downloading, Next, true, Percent: 42));
                    Draw(launch, Path.Combine(folder, $"launch-downloading-{tongue}.png"));
                    launch.Finish();

                    var zip = Screen(UpdateMoment.Launch, canInstall: false);
                    Draw(zip, Path.Combine(folder, $"launch-zip-{tongue}.png"));
                    zip.Finish();

                    var exit = Screen(UpdateMoment.Exit, canInstall: true);
                    Draw(exit, Path.Combine(folder, $"exit-installed-{tongue}.png"));
                    exit.Finish();

                    var exitZip = Screen(UpdateMoment.Exit, canInstall: false);
                    Draw(exitZip, Path.Combine(folder, $"exit-zip-{tongue}.png"));
                    exitZip.Finish();
                }
            }
            finally { L.Current = language; }
        });
    }

    /// <summary>The screen's inside on its own background, the width it has in the window.</summary>
    private static void Draw(UpdateWindow screen, string path)
    {
        var content = (FrameworkElement)screen.Content;
        screen.Content = null;
        var width = 424;
        var page = new Border { Background = Ui.PageFill, Child = content, Width = width };
        // Laid out twice: the first pass settles what changed since the last picture
        // (a line shown, the buttons greyed), the second gives the height it now needs.
        content.InvalidateMeasure();
        foreach (var part in All<FrameworkElement>(content)) part.InvalidateMeasure();
        var height = 0;
        for (var pass = 0; pass < 2; pass++)
        {
            page.Measure(new Size(width, double.PositiveInfinity));
            height = (int)Math.Ceiling(page.DesiredSize.Height);
            page.Arrange(new Rect(0, 0, width, height));
            page.UpdateLayout();
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(page);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(path)) encoder.Save(file);

        page.Child = null;
        screen.Content = content;
    }
}
