using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OctoPreview.ClientSettings;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// What is wanted after a transfer, in the third column under the summary: the
/// dated copies to go back to. The set's card above them is in
/// ClientSettingsPanel.Sets.cs.
/// </summary>
public sealed partial class ClientSettingsPanel
{
    /// <summary>How many copies are listed before "all copies".</summary>
    private const int PointsShown = 3;

    /// <summary>
    /// The copies and the standing order stand in the third column now, under
    /// the summary (see FillSteps); nothing is left under the steps.
    /// </summary>
    private void FillBelow()
    {
        _below.Children.Clear();
        _below.ColumnDefinitions.Clear();
    }

    /// <summary>
    /// Going back. Every write on this page left a dated copy of what it
    /// overwrote; the newest few are listed, a line each, with what it holds on
    /// the pointer - the newest first, because that is the one wanted nine
    /// times in ten, and every other one a press away for the tenth.
    /// </summary>
    private StackPanel RestoreBody()
    {
        var body = StepHead(L.T("ClientSettingsRestore"));

        var points = SettingsTransfer.Backups(_backupFolder)
            .Select(SettingsTransfer.Describe)
            .Where(info => info is not null)
            .Select(info => info!)
            .ToList();

        if (points.Count == 0)
        {
            body.Children.Add(Ui.Hint(L.T("ClientSettingsRestoreNone"), top: 8));
            return body;
        }

        var shown = _allPoints ? points : points.Take(PointsShown).ToList();
        for (var i = 0; i < shown.Count; i++) body.Children.Add(PointLine(shown[i], i));

        var tools = Ui.Row(top: 8);
        if (points.Count > PointsShown)
        {
            var all = Ui.SmallButton(_allPoints ? L.T("ClientSettingsRestoreFewer") : L.T("ClientSettingsRestoreAll", points.Count));
            AutomationProperties.SetAutomationId(all, "cs.restore.all");
            all.Margin = new Thickness(0, 0, 8, 0);
            all.Click += (_, _) => { _allPoints = !_allPoints; Rebuild(); };
            tools.Children.Add(all);
        }

        var folder = Ui.SmallButton(L.T("ClientSettingsBackups"));
        folder.Margin = new Thickness(0);
        folder.Click += (_, _) => OpenFolder(_backupFolder);
        tools.Children.Add(folder);
        body.Children.Add(tools);

        return body;
    }

    /// <summary>One copy: when, before what, and the button that goes back to it. Whose files it holds is on the pointer.</summary>
    private DockPanel PointLine(BackupInfo point, int index)
    {
        var line = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 8, 0, 0) };

        var undo = Ui.SmallButton(L.T("ClientSettingsUndoShort"));
        AutomationProperties.SetAutomationId(undo, "cs.undo." + index);
        undo.IsEnabled = _running == 0;
        undo.Click += (_, _) => Undo(point);
        DockPanel.SetDock(undo, Dock.Right);
        line.Children.Add(undo);

        var text = new TextBlock
        {
            Text = PointLabel(point),
            Foreground = index == 0 ? Ui.Ink : Ui.Sub,
            FontSize = Ui.BodySize,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetAutomationId(text, "cs.restore." + index);
        line.Children.Add(text);

        return line;
    }

    /// <summary>One line in the list: when, and before what.</summary>
    private static string PointLabel(BackupInfo point)
    {
        var pilots = point.Entries.Count(e => e.IsCharacter);
        var accounts = point.Entries.Count - pilots;
        var what = point.Note.Length > 0 ? point.Note : L.T("ClientSettingsRestoreCounts", pilots, accounts);
        return $"{point.When:dd.MM.yyyy HH:mm:ss}  ·  {what}";
    }

    /// <summary>Whose files a copy holds, by name - what going back to it will overwrite.</summary>
    private string PointHolds(BackupInfo point)
    {
        var profiles = point.Entries.Select(e => e.Installation + " / " + e.Profile).Distinct().ToList();
        var pilots = point.Entries.Where(e => e.IsCharacter).Select(e => NameOf(e.Id)).Distinct().ToList();
        var accounts = point.Entries.Where(e => !e.IsCharacter).Select(e => e.Id).Distinct()
            .Select(id =>
            {
                var file = _real.SelectMany(p => p.Accounts).FirstOrDefault(a => a.Id == id);
                return file is null ? L.T("ClientSettingsAccountId", id) : AccountName(file);
            })
            .ToList();

        var lines = new List<string> { L.T("ClientSettingsRestoreProfile", string.Join("; ", profiles)) };
        if (pilots.Count > 0) lines.Add(L.T("ClientSettingsRestorePilots", string.Join(", ", pilots)));
        if (accounts.Count > 0) lines.Add(L.T("ClientSettingsRestoreAccounts", string.Join("; ", accounts)));
        return string.Join("\n", lines);
    }
}
