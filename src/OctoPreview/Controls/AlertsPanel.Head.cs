using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// The notifications page's head, at its top right where every page keeps its
/// main button. Read from the right: notifications on or off - the page's main
/// button - then a small one for their sound, then the two scopes that are not
/// a rule, the general settings and the readings.
///
/// The two scopes were pinned rows above the list of rules until 08.11. The
/// owner moved them up here: they are opened once in a while, and the list
/// below is the rules and nothing else. The two switches were lines in the
/// general block, a click away from wherever the player was; now they are on
/// every scope of the page, and the head says at a glance whether anything is
/// on at all.
/// </summary>
public sealed partial class AlertsPanel
{
    private readonly StackPanel _head;
    private Button _readingsButton = null!;
    private Button _generalButton = null!;
    private Button _soundButton = null!;
    private Button _mainButton = null!;

    /// <summary>The head's buttons, for the window to put at the top right of the page.</summary>
    public FrameworkElement HeaderAction => _head;

    private StackPanel BuildHead()
    {
        _readingsButton = ScopeButton("", L.T("AlertScopeMeter"), "alert.head.meter", Scope.Meter);
        _generalButton = ScopeButton("", L.T("AlertScopeGeneral"), "alert.head.general", Scope.General);

        // Small: a glyph and a tooltip. Says which way it is by the glyph.
        _soundButton = Ui.Button("");
        _soundButton.Padding = new Thickness(8, 4, 8, 4);
        AutomationProperties.SetAutomationId(_soundButton, "alert.head.sound");
        _soundButton.Click += (_, _) =>
        {
            _config.AlertsMuted = !_config.AlertsMuted;
            _save();
            PaintHead();
        };

        // The page's main button. Filled with the accent while notifications are
        // on, plain while they are off - the page's one loud button is the
        // answer to "is anything on".
        _mainButton = Ui.Button("");
        AutomationProperties.SetAutomationId(_mainButton, "alert.head.main");
        _mainButton.Click += (_, _) =>
        {
            _config.WatchGameLogs = !_config.WatchGameLogs;
            _save();
            _applyWatch();
            PaintHead();
        };

        var head = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var button in new[] { _readingsButton, _generalButton, _soundButton, _mainButton })
        {
            if (head.Children.Count > 0) button.Margin = new Thickness(Ui.Gap2, 0, 0, 0);
            head.Children.Add(button);
        }
        PaintHead();
        return head;
    }

    /// <summary>A scope that is not a rule: a glyph and its name. Lit in the accent while it is the one open.</summary>
    private Button ScopeButton(string glyph, string text, string id, Scope scope)
    {
        var button = Ui.HeadButton(glyph, text, id);
        button.Click += (_, _) => PickScope(scope);
        return button;
    }

    private static StackPanel Face(string glyph, string? text) => Ui.HeadFace(glyph, text);

    /// <summary>Makes the head say what is on: the open scope, the sound, notifications at all.</summary>
    private void PaintHead()
    {
        if (_mainButton is null) return;   // a paint before the head is built

        Ui.LightHead(_readingsButton, _scope == Scope.Meter);
        Ui.LightHead(_generalButton, _scope == Scope.General);

        var heard = !_config.AlertsMuted;
        _soundButton.Content = Face(heard ? "" : "", null);
        AutomationProperties.SetName(_soundButton, L.T(heard ? "AlertSoundOnTip" : "AlertSoundOffTip"));
        _soundButton.Opacity = heard ? 1 : 0.7;

        var on = _config.WatchGameLogs;
        _mainButton.Content = Face("", L.T(on ? "AlertsOnButton" : "AlertsOffButton"));
        AutomationProperties.SetName(_mainButton, L.T(on ? "AlertsOnButton" : "AlertsOffButton"));
        if (on) Ui.Primary(_mainButton);
        else _mainButton.ClearValue(StyleProperty);
    }
}
