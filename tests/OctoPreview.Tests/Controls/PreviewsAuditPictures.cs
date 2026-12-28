using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Localization;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// Every view of "Previews and groups" at three sizes, for an eye: the window
/// as it opens, a laptop at 150 %, and the narrowest the window allows. Nothing
/// is asserted - set OCTOPREVIEW_SHOT_AUDIT to a folder to get the pictures.
/// </summary>
public sealed class PreviewsAuditPictures
{
    private static readonly (string Name, int Width, int Height)[] Sizes =
    {
        ("wide", 1320, 820),
        ("laptop", 1000, 640),
        ("narrow", 860, 460),   // the page inside the smallest window, 960 x 600
    };

    /// <summary>
    /// The whole window - menu, head, page, status line - at sizes to choose its
    /// smallest from: OCTOPREVIEW_SHOT_SMALLEST names the folder. The title bar
    /// is the window's own and is not in the picture: 32 px are taken off.
    /// </summary>
    [Fact]
    public void TheWindowAtItsSmallest()
    {
        var folder = PictureWanted("OCTOPREVIEW_SHOT_SMALLEST");
        if (folder is null) return;
        Directory.CreateDirectory(folder);

        Sta.Run(() =>
        {
            var language = L.Current;
            var motion = Shell.Motion;
            L.Current = Language.Russian;
            Shell.Motion = false;
            try
            {
                var (config, previews, panel) = PreviewsPanelTests.BuildForAudit();
                using (previews)
                {
                    var dps = config.AddCharacterGroup("DPS");
                    dps.Members.AddRange(new[] { "Fake Pilot 24", "Fake Pilot 17" });
                    panel.Rebuild();
                    var shell = new Shell(new[]
                    {
                        new Shell.Section("previews", "\uE8A9", L.T("TabPreviews"), panel, Action: panel.HeaderAction),
                        new Shell.Section("settings", "\uE713", L.T("TabGlobal"), new Grid(), Bottom: true),
                    }, false, _ => { }, new StatusLine());
                    shell.Select("previews");

                    foreach (var (width, height) in new[] { (760, 460), (900, 560), ((int)MainWindow.SmallestWidth, (int)MainWindow.SmallestHeight), (1000, 640) })
                    {
                        shell.NoteWidth(width);
                        foreach (var view in new[] { "all", "pilot" })
                        {
                            if (view == "all") Click(ById<Button>(panel.HeaderAction, "previews.all"));
                            else ClickRow(panel, "Fake Pilot 24");
                            Picture(shell, Path.Combine(folder, $"{width}x{height}-{view}.png"), width, height - 32);
                        }
                    }
                }
            }
            finally { L.Current = language; Shell.Motion = motion; }
        });
    }

    [Fact]
    public void EveryViewAtEverySize()
    {
        var folder = PictureWanted("OCTOPREVIEW_SHOT_AUDIT");
        if (folder is null) return;
        Directory.CreateDirectory(folder);

        Sta.Run(() =>
        {
            var language = L.Current;
            L.Current = Language.Russian;
            try
            {
                var (config, previews, panel) = PreviewsPanelTests.BuildForAudit();
                using (previews)
                {
                    config.DeveloperMode = true;
                    var dps = config.AddCharacterGroup("DPS с длинным названием группы");
                    dps.Members.AddRange(new[] { "Fake Pilot 24", "Fake Pilot 17" });
                    dps.SetSkipped("Fake Pilot 17", true);
                    dps.SetHotkey("Fake Pilot 24", "Ctrl+Shift+F12");
                    dps.Next = "Alt+D1";
                    var account = AppConfig.NewAccount();
                    config.AccountNames[account] = "Основной аккаунт флота";
                    config.PilotAccounts["Fake Pilot 14"] = account;
                    config.PilotAccounts["Fake Pilot 17"] = account;
                    var mixed = config.AddCharacterGroup("Смешанная");
                    mixed.Members.Add("Fake Pilot 24");
                    config.JoinMembers(mixed, new[] { account }, 1);
                    config.AddCharacterGroup("Пустая");
                    config.PinnedRegions.Add(new PinnedRegion { Name = "crop", Label = "оверлей", Character = "Fake Pilot 24", SourceWidth = 412, SourceHeight = 188, Enabled = true });
                    panel.Rebuild();

                    void Shot(string view)
                    {
                        foreach (var (name, width, height) in Sizes)
                            Picture(panel, Path.Combine(folder, $"{view}-{name}.png"), width, height);
                        // And the whole inspector, nothing below a scroll: every slider and button in view.
                        foreach (var width in new[] { 1000, 860 })
                            Picture(panel, Path.Combine(folder, $"{view}-full-{width}.png"), width, 2400);
                    }

                    Click(ById<Button>(panel.HeaderAction, "previews.all"));
                    Shot("01-all");
                    ClickRow(panel, "Fake Pilot 24");
                    Click(ById<Button>(panel, "pilot.crops"));
                    Shot("02-pilot");
                    ClickRow(panel, "DPS с длинным названием группы");
                    Shot("03-group");
                    ClickRow(panel, "Смешанная");
                    Shot("04-group-mixed");
                    ClickRow(panel, "Пустая");
                    Shot("05-group-empty");
                    ClickRow(panel, "Hot");
                    Shot("06-group-hot");
                    ClickRow(panel, "Основной аккаунт флота");
                    Shot("07-account");
                    Click(ById<Button>(panel.HeaderAction, "previews.accounts"));
                    Shot("08-accounts");
                    ById<RadioButton>(panel, "pilots.mode-accounts").IsChecked = true;
                    Shot("09-library-accounts");
                    ById<RadioButton>(panel, "pilots.mode-pilots").IsChecked = true;
                    Click(ById<Button>(panel, "pilots.toggle"));
                    Shot("10-library-folded");
                    Click(ById<Button>(panel, "pilots.toggle"));

                    panel.FillProfileMenu();
                    Click(All<Button>(panel.ProfileMenuCard).Last(b => AutomationProperties.GetAutomationId(b) == "profile.gear"));
                    Shot("11-profile");

                    panel.FillProfileMenu();
                    var card = panel.ProfileMenuCard;
                    var holder = (System.Windows.Controls.Primitives.Popup)card.Parent;
                    holder.Child = null;
                    Picture(card, Path.Combine(folder, "12-profile-menu.png"), 380, 340);
                    holder.Child = card;

                    var head = (FrameworkElement)panel.HeaderAction;
                    foreach (var width in new[] { 1000, 760 })
                        Picture(head, Path.Combine(folder, $"13-head-{width}.png"), width, 60);
                }
            }
            finally { L.Current = language; }
        });
    }
}
