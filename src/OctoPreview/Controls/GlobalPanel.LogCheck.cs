using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using OctoPreview.Localization;
using OctoPreview.Logs;

namespace OctoPreview.Controls;

/// <summary>
/// "Log check" under the logs folder in Settings: every pilot in a client, and
/// whether their game log and their Local log are being read. The status line
/// names who has none; this is where the player sees all of them, the good ones
/// too, and reads what to do about a missing one.
/// </summary>
public sealed partial class GlobalPanel
{
    private readonly StackPanel _logCheck = new() { Margin = new Thickness(0, Ui.Gap1, 0, 0) };
    private IReadOnlyList<PilotLogs>? _shownCheck;
    private bool _shownWatching;

    /// <summary>
    /// Shows the check. Called on every status update, so it redraws only when
    /// something changed - a login, a log found, a pilot gone.
    /// </summary>
    /// <param name="watching">Logs are watched and their folder is there; when not, there is nothing to check.</param>
    public void ShowLogCheck(IReadOnlyList<PilotLogs> pilots, bool watching)
    {
        if (_shownCheck is not null && watching == _shownWatching && _shownCheck.SequenceEqual(pilots)) return;
        _shownCheck = pilots.ToList();
        _shownWatching = watching;

        _logCheck.Children.Clear();

        if (!watching)
        {
            _logCheck.Children.Add(Said(L.T("LogCheckOff")));
            return;
        }

        if (pilots.Count == 0)
        {
            _logCheck.Children.Add(Said(L.T("LogCheckNobody")));
            return;
        }

        var table = new Grid();
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        foreach (var pilot in pilots.OrderBy(p => p.Character, System.StringComparer.OrdinalIgnoreCase))
        {
            var row = table.RowDefinitions.Count;
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var name = new TextBlock { Text = pilot.Character, Foreground = Ui.Ink, Margin = new Thickness(0, 2, Ui.Gap4, 2) };
            Place(table, name, row, 0);
            Place(table, State(L.T("LogCheckGame"), pilot.Game, $"logcheck.game.{pilot.Character}"), row, 1);
            Place(table, State(L.T("LogCheckLocal"), pilot.Local, $"logcheck.local.{pilot.Character}"), row, 2);
        }
        _logCheck.Children.Add(table);

        // What to do, once, under the table - only for what is actually missing.
        if (pilots.Any(p => p.Game == LogState.Missing))
            _logCheck.Children.Add(Said(L.T("LogCheckGameHint"), Ui.Ailing));
        if (pilots.Any(p => p.Local == LogState.Missing))
            _logCheck.Children.Add(Said(L.T("LogCheckLocalHint"), Ui.Ailing));
    }

    private static void Place(Grid table, UIElement element, int row, int column)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        table.Children.Add(element);
    }

    /// <summary>"game log: read", the state in its colour.</summary>
    private static TextBlock State(string log, LogState state, string id)
    {
        var (word, ink) = state switch
        {
            LogState.Read    => (L.T("LogStateRead"), Ui.Live),
            LogState.Missing => (L.T("LogStateMissing"), Ui.Ailing),
            _                => (L.T("LogStateWaiting"), Ui.Sub),
        };

        var text = new TextBlock { Margin = new Thickness(0, 2, Ui.Gap4, 2), FontSize = Ui.CaptionSize, VerticalAlignment = VerticalAlignment.Center };
        text.Inlines.Add(new Run(log + ": ") { Foreground = Ui.Sub });
        text.Inlines.Add(new Run(word) { Foreground = ink });
        AutomationProperties.SetAutomationId(text, id);
        AutomationProperties.SetName(text, word);
        return text;
    }

    private static TextBlock Said(string text, Brush? ink = null) => new()
    {
        Text = text,
        Foreground = ink ?? Ui.Sub,
        FontSize = Ui.CaptionSize,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, Ui.Gap1, 0, 0),
    };
}
