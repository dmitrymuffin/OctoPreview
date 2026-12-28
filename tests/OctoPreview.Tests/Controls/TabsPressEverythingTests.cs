using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OctoPreview.Alerts;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Logs;
using OctoPreview.Logs.Index;
using OctoPreview.Tests.ClientSettings;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// Every button, switch and choice on every other tab is pressed, at a wide
/// page and the narrowest, and the page must take it. What reaches outside -
/// a file or folder dialog, the browser, Explorer, a restart, CCP, a question
/// of Windows' own - is left out by name: a test cannot answer it.
/// </summary>
public sealed class TabsPressEverythingTests
{
    /// <summary>The controls that leave the page, by automation id or by the words on them.</summary>
    private static readonly HashSet<string> Outside = new(StringComparer.Ordinal)
    {
        // Transfer: the confirmation before writing, and CCP.
        "cs.apply", "cs.names",
        // Settings: the file dialogs of moving to another PC.
        "move.export", "move.import",
        // Settings: the update's button - the browser, or a download and a restart.
        "update.go",
        // Plans: the browser.
        "feedback.send",
        // Logs: a file dialog.
        "log.export",
    };

    /// <summary>Words of controls without an id that leave the page.</summary>
    private static readonly string[] OutsideWords =
    {
        // Notifications: a file dialog for a sound; a sound played aloud.
        "AlertPickSound", "AlertTest",
        // Settings: file and folder dialogs, Explorer, the zip on the desktop, the clipboard.
        "ImportButton", "LogPathPick", "DiagnosticsOpen", "DiagnosticsZip", "OpenShort", "Copy",
        // Transfer: Explorer, file dialogs, questions of Windows' own.
        "ClientSettingsBackups", "ClientSettingsExport", "ClientSettingsImport", "ClientSettingsWholeApply", "ClientSettingsUndoShort",
        // Logs: the clipboard.
        "QuickCopy", "CopyRows", "CopyText",
    };

    [Theory]
    [InlineData(1150)]
    [InlineData(660)]
    public void EveryControlOnEveryTabTakesAPress(double width)
    {
        Sta.Run(() =>
        {
            var words = OutsideWords.Select(k => OctoPreview.Localization.L.T(k)).ToHashSet(StringComparer.Ordinal);
            var pressed = 0;

            void PressAll(string tab, FrameworkElement page, DependencyObject? head, Action? reopen = null)
            {
                void Layout()
                {
                    page.Measure(new Size(width, 900));
                    page.Arrange(new Rect(0, 0, width, 900));
                    page.UpdateLayout();
                }
                Layout();
                var count = Controls(page, head, words).Count;
                for (var i = 0; i < count; i++)
                {
                    reopen?.Invoke();
                    Layout();
                    var now = Controls(page, head, words);
                    if (i >= now.Count) break;
                    var control = now[i];
                    try
                    {
                        Press(control);
                        Layout();
                        pressed++;
                    }
                    catch (Exception ex)
                    {
                        throw new Xunit.Sdk.XunitException($"{tab} at {width}: pressing {control.GetType().Name} '{AutomationProperties.GetAutomationId(control)}' / '{(control as ContentControl)?.Content as string ?? AutomationProperties.GetName(control)}' threw {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                    }
                }
            }

            var config = new AppConfig();
            var alerts = new AlertsPanel(config, () => { }, () => { }, _ => { }, new Border(),
                new MeterFeeder(new LiveStats()), () => new[] { "Fake Pilot 24", "Fake Pilot 17" });
            var head = (DependencyObject)alerts.HeaderAction;
            PressAll("alerts rule", alerts, head, () => ClickRow(alerts, OctoPreview.Localization.L.T("KindTackleScram")));
            PressAll("alerts neut", alerts, head, () => ClickRow(alerts, OctoPreview.Localization.L.T("KindCapDrainedFromUs")));
            PressAll("alerts general", alerts, head, () => { if (!Has<Button>(alerts, "alert.general.volume")) Click(ById<Button>(head, "alert.head.general")); });
            PressAll("alerts meter", alerts, head, () => Click(ById<Button>(head, "alert.head.meter")));

            var logs = new LogToolPanel(() => new LogIndex(), new ReportSettings(), () => new[] { "Fake Pilot 24", "Fake Pilot 14" }, () => { });
            PressAll("logs", logs, logs.HeaderAction);

            var (transfer, desk) = ClientSettingsPanelTests.BuildForAudit(new AppConfig());
            using (desk) PressAll("transfer", transfer, transfer.HeaderAction);

            using (var logFolder = new TempFolder("octo-press-global"))
            {
                var global = new GlobalPanel(new AppConfig(), LogFolders.Resolve(logFolder.Path), () => { });
                PressAll("settings", global, null);
            }

            Assert.True(pressed > 150, $"only {pressed} controls pressed");
        });
    }

    private static List<ButtonBase> Controls(DependencyObject page, DependencyObject? head, HashSet<string> words) =>
        All<ButtonBase>(page)
            .Concat(head is null ? Enumerable.Empty<ButtonBase>() : All<ButtonBase>(head))
            .Where(c => Shown(c) && c.IsEnabled)
            .Where(c => !Outside.Contains(AutomationProperties.GetAutomationId(c)) && !AutomationProperties.GetAutomationId(c).StartsWith("cs.undo.", StringComparison.Ordinal))
            .Where(c => !words.Contains((c as ContentControl)?.Content as string ?? "") && !words.Contains(AutomationProperties.GetName(c)))
            .ToList();

    private static void Press(ButtonBase control)
    {
        switch (control)
        {
            case RadioButton radio: radio.IsChecked = true; break;
            case ToggleButton toggle: toggle.IsChecked = toggle.IsChecked != true; break;
        }
        Click(control);
    }
}
