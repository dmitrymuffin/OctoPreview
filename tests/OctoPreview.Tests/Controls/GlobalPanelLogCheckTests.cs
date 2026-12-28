using System.Linq;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Localization;
using OctoPreview.Logs;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// "Log check" in Settings: every pilot in a client with the state of both
/// logs, and what to do - only for what is actually missing.
/// </summary>
public sealed class GlobalPanelLogCheckTests
{
    [Fact]
    public void EveryPilotIsListedAndOnlyWhatIsMissingGetsAHint()
    {
        Sta.Run(() =>
        {
            using var dir = new TempFolder("octo-global");
            var panel = new GlobalPanel(new AppConfig(), LogFolders.Resolve(dir.Path), () => { });

            panel.ShowLogCheck(new[]
            {
                new PilotLogs("Fake Pilot 18", LogState.Read, LogState.Read),
                new PilotLogs("Fake Pilot 23", LogState.Read, LogState.Missing),
            }, watching: true);

            Assert.Contains("Fake Pilot 18", Texts(panel));
            Assert.Contains("Fake Pilot 23", Texts(panel));
            Assert.Equal(L.T("LogStateMissing"), System.Windows.Automation.AutomationProperties.GetName(
                ById<System.Windows.Controls.TextBlock>(panel, "logcheck.local.Fake Pilot 23")));
            Assert.Contains(L.T("LogCheckLocalHint"), Texts(panel));
            Assert.DoesNotContain(L.T("LogCheckGameHint"), Texts(panel));

            // Nobody in the game, and logs not watched: each says so instead of an empty table.
            panel.ShowLogCheck(System.Array.Empty<PilotLogs>(), watching: true);
            Assert.Contains(L.T("LogCheckNobody"), Texts(panel));
            panel.ShowLogCheck(System.Array.Empty<PilotLogs>(), watching: false);
            Assert.Contains(L.T("LogCheckOff"), Texts(panel));
            Assert.DoesNotContain(L.T("LogCheckNobody"), Texts(panel));
        });
    }
}
