using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OctoPreview.Config;
using OctoPreview.Controls;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// Every button, switch and choice on every view of "Previews and groups" is
/// pressed once, at a narrow width and a wide one, and the page must take it:
/// no exception, the view still there after. What each one does is the other
/// tests' business; this one is the hand that presses everything.
/// </summary>
public sealed class PreviewsPressEverythingTests
{
    /// <summary>
    /// What opens a dialog of Windows' own even with no window around it, which a
    /// test cannot answer: clearing the base profile asks first.
    /// </summary>
    private static readonly HashSet<string> Asks = new() { "profile.clear" };

    [Theory]
    [InlineData(1320)]
    [InlineData(700)]
    public void EveryControlOnEveryViewTakesAPress(double width)
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = PreviewsPanelTests.BuildForAudit();
            using (previews)
            {
                config.DeveloperMode = true;
                var account = AppConfig.NewAccount();
                config.AccountNames[account] = "Fleet";
                config.PilotAccounts["Fake Pilot 14"] = account;
                var mixed = config.AddCharacterGroup("Mixed");
                mixed.Members.Add("Fake Pilot 24");
                config.JoinMembers(mixed, new[] { account }, 1);
                config.PinnedRegions.Add(new PinnedRegion { Name = "crop", Label = "crop", Character = "Fake Pilot 24", SourceWidth = 100, SourceHeight = 50, Enabled = true });
                panel.Rebuild();

                void Layout()
                {
                    panel.Measure(new Size(width, 800));
                    panel.Arrange(new Rect(0, 0, width, 800));
                    panel.UpdateLayout();
                }

                // Each view, and how to get back to it after a press took the page elsewhere.
                var views = new (string Name, Action Open)[]
                {
                    ("all", () => Click(ById<Button>(panel.HeaderAction, "previews.all"))),
                    ("pilot", () => { ClickRow(panel, "Fake Pilot 24"); if (!Has<Button>(panel, "crop.toggle")) Click(ById<Button>(panel, "pilot.crops")); }),
                    ("group", () => ClickRow(panel, "Logi")),
                    ("mixed", () => ClickRow(panel, "Mixed")),
                    ("hot", () => ClickRow(panel, "Hot")),
                    ("account", () => ClickRow(panel, "Fleet")),
                    ("accounts", () => { if (!Has<Button>(panel, "accounts.add")) Click(ById<Button>(panel.HeaderAction, "previews.accounts")); }),
                    ("profile", () => { panel.FillProfileMenu(); Click(All<Button>(panel.ProfileMenuCard).Last(b => AutomationProperties.GetAutomationId(b) == "profile.gear")); }),
                };

                var pressed = 0;
                foreach (var (view, open) in views)
                {
                    open();
                    Layout();
                    var count = Controls(panel).Count;
                    for (var i = 0; i < count; i++)
                    {
                        // A press may have deleted what the view shows - a group, a pilot: then the view is done.
                        try { open(); }
                        catch (InvalidOperationException) { break; }
                        Layout();
                        var now = Controls(panel);
                        if (i >= now.Count) break;
                        var control = now[i];
                        var id = AutomationProperties.GetAutomationId(control);
                        try
                        {
                            Press(control);
                            Layout();
                            pressed++;
                        }
                        catch (Exception ex)
                        {
                            throw new Xunit.Sdk.XunitException($"{view} at {width}: pressing {control.GetType().Name} '{id}' / '{AutomationProperties.GetName(control)}' threw {ex.GetType().Name}: {ex.Message}");
                        }
                    }
                }
                Assert.True(pressed > 60, $"only {pressed} controls pressed");
            }
        });
    }

    /// <summary>The page's controls on show now, in tree order, and the head's.</summary>
    private static List<ButtonBase> Controls(PreviewsPanel panel) =>
        All<ButtonBase>(panel)
            .Concat(All<ButtonBase>((DependencyObject)panel.HeaderAction))
            .Where(c => Shown(c) && c.IsEnabled && !Asks.Contains(AutomationProperties.GetAutomationId(c)))
            // The head's profile switcher opens a popup that needs a window.
            .Where(c => AutomationProperties.GetAutomationId(c) != "profile.switcher")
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
