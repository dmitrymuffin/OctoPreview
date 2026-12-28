using System.Windows.Automation;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using OctoPreview.Alerts;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Localization;
using OctoPreview.Logs;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// The notifications page shows one scope at a time - the general settings
/// with the current-system label, the DPS meter, or the picked rule - and the
/// rule's settings are all still there, in three blocks. The two scopes that
/// are not rules open from the page's head, beside the switches for everything.
/// </summary>
public sealed class AlertsPanelTests
{
    private static bool HeadingShown(DependencyObject page, Func<string, bool> text) =>
        All<TextBlock>(page).Any(t => text(t.Text) && t.FontWeight == FontWeights.SemiBold && Shown(t));

    [Fact]
    public void NotShootingHasItsTwoPausesAndTheyAreKept()
    {
        Sta.Run(() =>
        {
            var config = new AppConfig();
            var panel = new AlertsPanel(config, () => { }, () => { }, _ => { }, new Border(),
                new MeterFeeder(new LiveStats()), () => Array.Empty<string>());

            bool Titled(string key) => All<TextBlock>(panel).Any(t => t.Text == L.T(key) && Shown(t));
            Assert.False(Titled("NotShootingSilenceTitle"));

            ClickRow(panel, L.T("KindNotShooting"));
            Assert.True(Titled("NotShootingSilenceTitle") && Titled("NotShootingMissileTitle"));

            var boxes = All<TextBox>(panel).Where(Shown).ToList();
            boxes.Single(b => b.Text == "30").Text = "25";     // the pause: thirty seconds as it comes
            boxes.Single(b => b.Text == "15").Text = "40";     // and fifteen more for missiles

            var rule = config.Alerts.Single(r => r.Kind == nameof(EventKind.NotShooting));
            Assert.Equal(25, rule.SilenceSeconds);
            Assert.Equal(40, rule.MissileSeconds);
        });
    }

    [Fact]
    public void TheIntelRuleTakesItsChannelsFromAListAndItsSystemsAsTyped()
    {
        Sta.Run(() =>
        {
            var config = new AppConfig();
            var followed = 0;
            var panel = new AlertsPanel(config, () => { }, () => followed++, _ => { }, new Border(),
                new MeterFeeder(new LiveStats()), () => Array.Empty<string>(),
                channels: () => new[] { "Fake Intel", "Fake Corp" });
            var rule = config.Alerts.Single(r => r.Kind == nameof(EventKind.Intel));

            ClickRow(panel, L.T("KindIntel"));

            CheckBox Chip(string channel) => All<CheckBox>(panel).Single(c =>
                AutomationProperties.GetAutomationId(c) == "intel.channel." + channel && Shown(c));
            Assert.False(Chip("Fake Intel").IsChecked);
            Chip("Fake Intel").IsChecked = true;
            Chip("Fake Corp").IsChecked = true;
            Chip("Fake Corp").IsChecked = false;
            Assert.Equal(new[] { "Fake Intel" }, rule.Channels);

            var systems = All<TextBox>(panel).Single(b => AutomationProperties.GetAutomationId(b) == "intel.systems" && Shown(b));
            systems.Text = "ro-0pz, 1acj-6";
            Assert.Equal(new[] { "RO-0PZ", "1ACJ-6" }, rule.Systems);
            Assert.True(followed >= 4);                               // the watcher is told at every change

            // Not for this rule: which client is in front has nothing to do with a channel's line.
            Assert.DoesNotContain(All<TextBlock>(panel), t => t.Text == L.T("ActiveClientTitle") && Shown(t));

            var clear = All<CheckBox>(panel).Single(c => AutomationProperties.GetName(c) == L.T("IntelClearTitle") && Shown(c));
            Assert.True(clear.IsChecked);
            clear.IsChecked = false;
            Assert.False(rule.IgnoreClear);

            var near = All<CheckBox>(panel).Single(c => AutomationProperties.GetName(c) == L.T("IntelNearTitle") && Shown(c));
            Assert.True(near.IsChecked);
            near.IsChecked = false;
            Assert.False(rule.NearSpelling);

            var own = All<CheckBox>(panel).Single(c => AutomationProperties.GetName(c) == L.T("IntelOwnTitle") && Shown(c));
            Assert.False(own.IsChecked);
            own.IsChecked = true;
            Assert.True(rule.OwnPilots);

            // OCTOPREVIEW_SHOT_INTEL gets the rule's page as a picture, in Russian.
            if (PictureWanted("OCTOPREVIEW_SHOT_INTEL") is { } shot)
            {
                var language = L.Current;
                L.Current = L.Parse("ru");
                try
                {
                    var many = new[] { "Fake Intel", "Fake Corp", "Alliance", "Fleet", "wc.Fake+Tr+Ge", "Fake Fight Club", "Fake Recruitment", "Fake Logi" };
                    var page = new AlertsPanel(config, () => { }, () => { }, _ => { }, new Border(),
                        new MeterFeeder(new LiveStats()), () => Array.Empty<string>(), channels: () => many);
                    ClickRow(page, L.T("KindIntel"));
                    Picture(page, shot, width: 1100);
                    Picture(page, shot.Replace(".png", "-narrow.png"), width: 820);
                }
                finally { L.Current = language; }
            }
        });
    }

    [Fact]
    public void AChannelPickedEarlierIsStillThereToUnpickWhenItsLogsAreGone()
    {
        Sta.Run(() =>
        {
            var config = new AppConfig();
            var rule = config.Alerts.Single(r => r.Kind == nameof(EventKind.Intel));
            rule.Channels = new System.Collections.Generic.List<string> { "Fake Old Intel" };
            var panel = new AlertsPanel(config, () => { }, () => { }, _ => { }, new Border(),
                new MeterFeeder(new LiveStats()), () => Array.Empty<string>());

            ClickRow(panel, L.T("KindIntel"));

            var chip = All<CheckBox>(panel).Single(c => AutomationProperties.GetAutomationId(c) == "intel.channel.Fake Old Intel" && Shown(c));
            Assert.True(chip.IsChecked);
        });
    }

    [Fact]
    public void OneScopeIsOnScreenAtATimeAndARulesSettingsAreAllStillThere()
    {
        Sta.Run(() =>
        {
            var config = new AppConfig();
            Assert.NotEmpty(config.Alerts);

            var shot = PictureWanted("OCTOPREVIEW_SHOT_ALERTS");
            var language = L.Current;
            if (shot is not null) L.Current = L.Parse("ru");

            var saves = 0;
            var panel = new AlertsPanel(config, () => saves++, () => { }, _ => { }, new Border(),
                new MeterFeeder(new LiveStats()), () => new[] { "Fake Pilot 24", "Fake Pilot 17" });

            if (shot is not null)
            {
                // The three scopes, one picture each: a rule, the general switches, the meter.
                Picture(panel, shot, width: 1100);
                Click(ById<Button>(panel.HeaderAction, "alert.head.general"));
                Picture(panel, shot.Replace(".png", "-general.png"), width: 1100);
                ClickRow(panel, L.T("KindCapDrainedFromUs"));
                Picture(panel, shot.Replace(".png", "-neut.png"), width: 1100);
                ClickRow(panel, L.T("KindNotShooting"));
                Picture(panel, shot.Replace(".png", "-noshoot.png"), width: 1100);
                Click(ById<Button>(panel.HeaderAction, "alert.head.meter"));
                Picture(panel, shot.Replace(".png", "-meter.png"), width: 1100, height: 900);
                L.Current = language;
                return;
            }

            bool Rule() => HeadingShown(panel, t => t.StartsWith(L.T("AlertRuleSection") + ": "));
            bool Sound() => HeadingShown(panel, t => t == L.T("AlertSoundSection"));
            bool Look() => HeadingShown(panel, t => t == L.T("LookSection"));
            bool Watch() => HeadingShown(panel, t => t == L.T("WatchSection"));
            bool Readings() => HeadingShown(panel, t => t == L.T("ReadingsSection"));
            bool Sys() => HeadingShown(panel, t => t == L.T("SystemSection"));

            // It opens on the first rule: its three blocks, and none of the general ones above them.
            Assert.True(Rule() && Sound() && Look());
            Assert.False(Watch() || Readings() || Sys());

            // General: the switches for everything, and the current-system label with them.
            Click(ById<Button>(panel.HeaderAction, "alert.head.general"));
            Assert.True(Watch() && Sys());
            Assert.False(Rule() || Sound() || Look() || Readings());

            // The DPS meter: the readings, how they are drawn, and nothing else.
            Click(ById<Button>(panel.HeaderAction, "alert.head.meter"));
            Assert.True(Readings());
            Assert.False(Watch() || Sys() || Rule());
            foreach (var key in new[] { "ReadingsModelNumbers", "ReadingsModelBalance", "ReadingsModelBars" })
                Assert.Contains(All<RadioButton>(panel), b => (b.Content as string) == L.T(key) && Shown(b));

            Assert.Equal(MeterModel.Numbers, config.Readings.Model);
            All<RadioButton>(panel).First(b => (b.Content as string) == L.T("ReadingsModelBalance")).IsChecked = true;
            Assert.Equal(MeterModel.Balance, config.Readings.Model);

            // Back to a rule, and its switches still do what they did.
            var rule = config.Alerts[0];
            rule.Enabled = true;
            var caption = L.T("Kind" + rule.Kind) == "Kind" + rule.Kind ? rule.Kind : L.T("Kind" + rule.Kind);
            ClickRow(panel, caption);
            Assert.True(Rule() && Sound() && Look());

            var on = All<CheckBox>(panel).First(c => System.Windows.Automation.AutomationProperties.GetName(c) == L.T("RuleOnTitle") && Shown(c));
            Assert.True(on.IsChecked);
            on.IsChecked = false;
            Assert.False(rule.Enabled);
            Assert.True(saves > 0);

            // The look opens on three presets and a preview playing it, with the fine fields open beside them.
            Assert.Contains(All<AlertPreview>(panel), Shown);
            Assert.DoesNotContain(All<Button>(panel), b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "alert.more");

            // Everything a rule has is on the page: sound switch, file, test, volume, the four channels, the word, the colour,
            // the demo. There is no "ring" among the channels: the ring says which client is in front.
            foreach (var key in new[] { "AlertSoundOn", "LookFill", "LookOverlay", "LookCaption", "LookRow" })
                Assert.Contains(All<CheckBox>(panel), c => ((c.Content as string) ?? System.Windows.Automation.AutomationProperties.GetName(c)) == L.T(key) && Shown(c));
            foreach (var key in new[] { "AlertPickSound", "AlertTest", "LookShow" })
                Assert.Contains(All<Button>(panel), b => (b.Content as string) == L.T(key) && Shown(b));
        });
    }

    /// <summary>
    /// A preset is one click and sets how loud the look is; fields set by hand to
    /// something else read as "own"; and the active client is one choice that
    /// names the two old flags' combinations.
    /// </summary>
    [Fact]
    public void APresetSetsTheLookAndTheActiveClientIsOneChoice()
    {
        Sta.Run(() =>
        {
            var config = new AppConfig();
            var panel = new AlertsPanel(config, () => { }, () => { }, _ => { }, new Border(),
                new MeterFeeder(new LiveStats()), () => new[] { "Fake Pilot 24" });
            var rule = config.Alerts[0];
            var caption = L.T("Kind" + rule.Kind) == "Kind" + rule.Kind ? rule.Kind : L.T("Kind" + rule.Kind);
            ClickRow(panel, caption);

            RadioButton Choice(string id) => All<RadioButton>(panel).Single(b =>
                System.Windows.Automation.AutomationProperties.GetAutomationId(b) == id && Shown(b));

            Choice("alert.LookAlarm").IsChecked = true;
            Assert.True(OctoPreview.Alerts.LookPreset.Alarm.Matches(rule.Look));
            Assert.Equal(Blink.Pulse, rule.Look.Blink);
            Assert.True(Choice("alert.LookAlarm").IsChecked);       // the page was redrawn with it

            rule.Look.FillStrength = 33;                             // by hand: none of the three
            Assert.Null(OctoPreview.Alerts.LookPreset.Of(rule.Look));

            // None lit, and a line - not a fourth button - says where it is set.
            ClickRow(panel, caption);
            Assert.DoesNotContain(All<RadioButton>(panel), b => Shown(b) && b.IsChecked == true
                && System.Windows.Automation.AutomationProperties.GetAutomationId(b).StartsWith("alert.Look"));
            Assert.True(Shown(All<TextBlock>(panel).Single(t => System.Windows.Automation.AutomationProperties.GetAutomationId(t) == "alert.own")));

            var active = All<ComboBox>(panel).Single(b =>
                System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "alert.active" && Shown(b));
            active.SelectedIndex = 2;                                // nothing on the client in front
            Assert.True(rule.OnlyWhenUnfocused && rule.ShowOnlyWhenUnfocused);
            active.SelectedIndex = 1;                                // seen, not heard
            Assert.True(rule.OnlyWhenUnfocused);
            Assert.False(rule.ShowOnlyWhenUnfocused);
        });
    }

    /// <summary>
    /// The head's two switches are the ones for everything: notifications on or
    /// off, which is whether the logs are read at all, and their sound. The main
    /// one is the page's loud button while notifications are on.
    /// </summary>
    [Fact]
    public void TheHeadTurnsNotificationsAndTheirSoundOnAndOff()
    {
        Sta.Run(() =>
        {
            var config = new AppConfig();
            var applied = 0;
            var panel = new AlertsPanel(config, () => { }, () => applied++, _ => { }, new Border(),
                new MeterFeeder(new LiveStats()), () => new[] { "Fake Pilot 24" });

            var main = ById<Button>(panel.HeaderAction, "alert.head.main");
            var sound = ById<Button>(panel.HeaderAction, "alert.head.sound");

            // A fresh setup reads no logs: the button says so, and is plain.
            Assert.False(config.WatchGameLogs);
            Assert.Contains(L.T("AlertsOffButton"), Texts(main));
            Assert.NotSame(Ui.PrimaryButtonStyle(), main.Style);

            Click(main);
            Assert.True(config.WatchGameLogs);
            Assert.Equal(1, applied);
            Assert.Contains(L.T("AlertsOnButton"), Texts(main));
            Assert.Same(Ui.PrimaryButtonStyle(), main.Style);

            Click(main);
            Assert.False(config.WatchGameLogs);
            Assert.Equal(2, applied);
            Assert.Contains(L.T("AlertsOffButton"), Texts(main));

            Assert.False(config.AlertsMuted);
            Click(sound);
            Assert.True(config.AlertsMuted);
            Assert.Equal(L.T("AlertSoundOffTip"), AutomationProperties.GetName(sound));
            Click(sound);
            Assert.False(config.AlertsMuted);

            // The list is the rules and nothing else: the scopes left it for the head.
            Assert.DoesNotContain(L.T("AlertScopeGeneral"), Texts(panel));
            Assert.DoesNotContain(L.T("AlertScopeMeter"), Texts(panel));
        });
    }

    /// <summary>
    /// Whether a notification is seen on a preview at all depends on what the
    /// preview does with its picture. The rule's look says so when the picture
    /// stays, with the one press that changes it; the general page has the
    /// setting itself.
    /// </summary>
    [Fact]
    public void ARuleSaysWhenThePictureHidesItAndOnePressFixesIt()
    {
        Sta.Run(() =>
        {
            var config = new AppConfig();
            config.Preview.Picture = PreviewPicture.Always;
            var panel = new AlertsPanel(config, () => { }, () => { }, _ => { }, new Border(),
                new MeterFeeder(new LiveStats()), () => new[] { "Fake Pilot 24" });

            Button Fix() => All<Button>(panel).SingleOrDefault(b =>
                System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "alert.picture-fix" && Shown(b))!;

            Assert.Contains(L.T("LookPictureOn"), Texts(panel));
            Click(Fix());
            Assert.Equal(PreviewPicture.HideOnEvent, config.Preview.Picture);
            Assert.Null(Fix());

            // The setting itself has one home, with the previews: the general
            // scope here only says so and goes there.
            Click(ById<Button>(panel.HeaderAction, "alert.head.general"));
            Assert.DoesNotContain(All<RadioButton>(panel), b =>
                (System.Windows.Automation.AutomationProperties.GetAutomationId(b) ?? "").StartsWith("picture."));
            var asked = 0;
            panel.PictureSettingsRequested += () => asked++;
            Click(All<Button>(panel).Single(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "alert.picture-open"));
            Assert.Equal(1, asked);
        });
    }
}
