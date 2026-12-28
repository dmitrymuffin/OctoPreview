using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Localization;
using OctoPreview.Logs;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests;

/// <summary>
/// "Start with Windows" (owner, 28.12). The registry itself is not touched
/// here: the reading of a Run line is tested as text, and the row of the
/// settings against a stand-in. A settings page built without one - every
/// other test, and the one that presses everything - has no such row at all.
/// </summary>
public sealed class AutostartTests
{
    private const string Exe = @"C:\Users\Fake Pilot\AppData\Local\OctoPreview\current\OctoPreview.exe";

    [Fact]
    public void TheLineIsThePathInQuotes() =>
        Assert.Equal("\"" + Exe + "\"", Autostart.Command(Exe));

    [Theory]
    [InlineData("\"C:\\Users\\Fake Pilot\\AppData\\Local\\OctoPreview\\current\\OctoPreview.exe\"", true)]
    [InlineData("\"c:\\users\\fake pilot\\appdata\\local\\octopreview\\CURRENT\\octopreview.exe\"", true)]
    [InlineData("\"C:\\Users\\Fake Pilot\\AppData\\Local\\OctoPreview\\current\\OctoPreview.exe\" --tray", true)]
    [InlineData("C:\\Users\\Fake Pilot\\AppData\\Local\\OctoPreview\\current\\OctoPreview.exe", true)]
    [InlineData("C:\\Users\\Fake Pilot\\AppData\\Local\\OctoPreview\\current\\OctoPreview.exe --tray", true)]
    [InlineData("\"D:\\Games\\OctoPreview\\OctoPreview.exe\"", false)]      // another copy
    [InlineData("\"C:\\Users\\Fake Pilot\\AppData\\Local\\OctoPreview\\current\\OctoPreview.exe", false)]   // a quote never closed
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ALineIsOursOnlyWhenItStartsThisVeryExe(string? line, bool ours) =>
        Assert.Equal(ours, Autostart.PointsAt(line, Exe));

    [Theory]
    [InlineData(new byte[] { 2, 0, 0, 0 }, false)]
    [InlineData(new byte[] { 6, 0, 0, 0 }, false)]
    [InlineData(new byte[] { 3, 0, 0, 0 }, true)]      // turned off in Task Manager
    [InlineData(new byte[] { 7, 0, 0, 0 }, true)]
    [InlineData(new byte[0], false)]
    [InlineData(null, false)]
    public void TaskManagersOffIsOff(byte[]? mark, bool disabled) =>
        Assert.Equal(disabled, Autostart.DisabledByWindows(mark));

    private sealed class Fake : IAutostart
    {
        public bool On { get; set; }
        public bool Refuses { get; set; }
        public int Asked { get; private set; }

        public void Set(bool on)
        {
            Asked++;
            if (Refuses) throw new UnauthorizedAccessException("no");
            On = on;
        }
    }

    private static GlobalPanel Panel(IAutostart? autostart, TempFolder logs) =>
        new(new AppConfig(), LogFolders.Resolve(logs.Path), () => { }, autostart);

    [Fact]
    public void APageBuiltWithoutItHasNoRow() => Sta.Run(() =>
    {
        using var logs = new TempFolder("octo-autostart");
        var panel = Panel(null, logs);
        Assert.False(Has<CheckBox>(panel, "settings.autostart"));
        Assert.DoesNotContain(L.T("AutostartRow"), Texts(panel));
    });

    [Fact]
    public void TheSwitchShowsWhatWindowsHasAndChangesIt() => Sta.Run(() =>
    {
        using var logs = new TempFolder("octo-autostart");
        var windows = new Fake { On = true };
        var panel = Panel(windows, logs);

        var box = ById<CheckBox>(panel, "settings.autostart");
        Assert.True(box.IsChecked);
        Assert.Contains(L.T("AutostartRow"), Texts(panel));

        box.IsChecked = false;
        Assert.False(windows.On);
        box.IsChecked = true;
        Assert.True(windows.On);
        Assert.Equal(2, windows.Asked);
        Assert.False(Shown(ById<TextBlock>(panel, "settings.autostart-said")));
    });

    [Fact]
    public void ItSitsInGeneralRightUnderOnStart() => Sta.Run(() =>
    {
        using var logs = new TempFolder("octo-autostart");
        var panel = Panel(new Fake(), logs);
        var texts = Texts(panel).ToList();
        Assert.True(texts.IndexOf(L.T("OnStart")) < texts.IndexOf(L.T("AutostartRow")));
        Assert.True(texts.IndexOf(L.T("AutostartRow")) < texts.IndexOf(L.T("ShowPortraits")));
    });

    [Fact]
    public void AChangeWindowsRefusesIsSaidWithItsCodeAndTheSwitchGoesBack() => Sta.Run(() =>
    {
        using var logs = new TempFolder("octo-autostart");
        var windows = new Fake { On = false, Refuses = true };
        var panel = Panel(windows, logs);

        var box = ById<CheckBox>(panel, "settings.autostart");
        box.IsChecked = true;

        Assert.False(box.IsChecked);
        Assert.Equal(1, windows.Asked);      // going back is not a second try
        var said = ById<TextBlock>(panel, "settings.autostart-said");
        Assert.True(Shown(said));
        Assert.Contains(L.T("AutostartFailed"), said.Text);
        Assert.Contains("WIN-02", said.Text);
    });

    /// <summary>OCTOPREVIEW_SHOT_AUTOSTART gets the settings page with the row, as a picture.</summary>
    [Fact]
    public void Picture() => Sta.Run(() =>
    {
        if (PictureWanted("OCTOPREVIEW_SHOT_AUTOSTART") is not { } folder) return;
        System.IO.Directory.CreateDirectory(folder);
        using var logs = new TempFolder("octo-autostart");
        var language = L.Current;
        L.Current = Language.Russian;
        try
        {
            Page.Picture(Panel(new Fake { On = true }, logs), System.IO.Path.Combine(folder, "settings.png"), 860, 560);
        }
        finally { L.Current = language; }
    });
}
