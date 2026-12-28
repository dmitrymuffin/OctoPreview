using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using OctoPreview.Alerts;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Localization;
using OctoPreview.Logs;
using OctoPreview.Logs.Index;
using OctoPreview.Tests.ClientSettings;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// Every tab but "Previews and groups" (see PreviewsAuditPictures), for an eye:
/// each view at the window's two widths and full length, nothing below a
/// scroll. Set OCTOPREVIEW_SHOT_TABS to a folder to get them.
/// </summary>
public sealed class TabsAuditPictures
{
    // The window as it opens, and the page inside the smallest window (960 x 600).
    private static readonly int[] Widths = { 1150, 860 };

    private static void Shots(FrameworkElement page, string folder, string name)
    {
        foreach (var width in Widths)
            Picture(page, Path.Combine(folder, $"{name}-{width}.png"), width, 2200);
    }

    [Fact]
    public void EveryTab()
    {
        var folder = PictureWanted("OCTOPREVIEW_SHOT_TABS");
        if (folder is null) return;
        Directory.CreateDirectory(folder);

        Sta.Run(() =>
        {
            var language = L.Current;
            L.Current = Language.Russian;
            try
            {
                // Notifications: a rule, the general settings, the readings.
                var config = new AppConfig();
                var alerts = new AlertsPanel(config, () => { }, () => { }, _ => { }, new Border(),
                    new MeterFeeder(new LiveStats()), () => new[] { "Fake Pilot 24", "Fake Pilot 17" });
                Shots(alerts, folder, "alerts-rule");
                ClickRow(alerts, L.T("KindCapDrainedFromUs"));
                Shots(alerts, folder, "alerts-neut");
                Click(ById<Button>(alerts.HeaderAction, "alert.head.general"));
                Shots(alerts, folder, "alerts-general");
                Click(ById<Button>(alerts.HeaderAction, "alert.head.meter"));
                Shots(alerts, folder, "alerts-meter");
                foreach (var width in new[] { 1180, 760 })
                    Picture((FrameworkElement)alerts.HeaderAction, Path.Combine(folder, $"alerts-head-{width}.png"), width, 60);

                // Logs.
                var logs = new LogToolPanel(() => new LogIndex(), new ReportSettings(), () => new[] { "Fake Pilot 24", "Fake Pilot 14" }, () => { }) { ExportFolders = LogFolders.Resolve(Path.GetTempPath()) };
                Shots(logs, folder, "logs");

                // Settings transfer, over a desk of settings files.
                var transferConfig = new AppConfig();
                var (transfer, desk) = ClientSettingsPanelTests.BuildForAudit(transferConfig);
                using (desk) Shots(transfer, folder, "transfer");

                // Settings.
                using (var logFolder = new TempFolder("octo-audit-global"))
                {
                    var global = new GlobalPanel(new AppConfig(), LogFolders.Resolve(logFolder.Path), () => { });
                    Shots(global, folder, "settings");
                }

            }
            finally { L.Current = language; }
        });
    }
}
