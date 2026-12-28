using System;
using System.IO;
using System.Reflection;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Localization;
using OctoPreview.Logs;
using OctoPreview.Logs.Report;
using Xunit;

namespace OctoPreview.Tests.Controls;

/// <summary>The log tab with a quick report on it, for an eye: OCTOPREVIEW_SHOT_QUICK names the picture, OCTOPREVIEW_REAL_LOGS the logs.</summary>
public sealed class QuickReportsPicture
{
    [Fact]
    public void TheLogTabWithAQuickReport()
    {
        var path = Page.PictureWanted("OCTOPREVIEW_SHOT_QUICK");
        var root = Environment.GetEnvironmentVariable("OCTOPREVIEW_REAL_LOGS");
        if (path is null || string.IsNullOrEmpty(root)) return;

        var folders = new LogFolders(root, Path.Combine(root, "Gamelogs"), Path.Combine(root, "Chatlogs"));
        var index = new ReportBuilder(folders).Build(new ReportRequest(
            new DateTime(2026, 10, 6, 0, 0, 0, DateTimeKind.Utc), new DateTime(2026, 10, 7, 0, 0, 0, DateTimeKind.Utc),
            new System.Collections.Generic.HashSet<string> { "Fake Pilot 24" }, ReportKinds.Combat, false)).Index;

        Sta.Run(() =>
        {
            var language = L.Current;
            L.Current = Language.Russian;
            try
            {
                foreach (var kind in new[] { QuickReport.DamageOut, QuickReport.Fight, QuickReport.DamageIn })
                {
                    var settings = new ReportSettings { Pilots = { "Fake Pilot 24" } };
                    var panel = new LogToolPanel(() => index, settings, () => new[] { "Fake Pilot 24" }, () => { });
                    typeof(LogToolPanel).GetMethod("ShowQuick", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(panel, new object[] { kind });
                    Page.Picture(panel, path.Replace(".png", $"-{kind}.png"), 1100, 820);
                }
            }
            finally { L.Current = language; }
        });
    }
}
