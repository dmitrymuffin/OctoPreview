using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

public sealed partial class PreviewsPanel
{
    private string AccountTitle(string key) => TitleOf(_config, key);

    private string AccountSignature() => $"{_account}|{AccountTitle(_account)}|" +
        string.Join("|", _config.AccountPilots(_account).Select(pilot => $"{pilot}:{_groups.Resolve(GroupKind.Character, pilot)?.HasCharacter}")) +
        "|" + (_config.Active.AccountPlacements.GetValueOrDefault(_account)?.Positioned == true);

    private View AccountView()
    {
        var key = _account;
        var pilots = _config.AccountPilots(key).ToArray();
        var head = Head(AccountCard(pilots), AccountTitle(key),
            new[] { Fact(L.T("AccountEntity")), Fact(L.T("PilotsCount", pilots.Length)) }, id: "account.title");

        var members = new StackPanel();
        if (pilots.Length == 0) members.Children.Add(Explain(L.T("AccountUnknownName"), 0));
        foreach (var pilot in pilots)
        {
            var row = new DockPanel { LastChildFill = true, MinHeight = 36 };
            var face = Face(pilot, 26);
            face.Margin = new Thickness(0, 0, Ui.Gap2, 0);
            DockPanel.SetDock(face, Dock.Left);
            row.Children.Add(face);
            var state = Fact(L.T(_groups.Resolve(GroupKind.Character, pilot)?.HasCharacter == true ? "StateRunning" : "StateOffline"));
            DockPanel.SetDock(state, Dock.Right);
            row.Children.Add(state);
            row.Children.Add(new TextBlock
            {
                Text = pilot, Foreground = Ui.Ink, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            var open = Ui.Bare(row, "account.open-pilot", pilot);
            open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            open.Click += (_, _) => PickPilot(pilot);
            members.Children.Add(open);
        }

        var go = Ui.Primary(FootButton("\uE72A", L.T("SwitchToClient"), "account.switch"));
        go.IsEnabled = _groups.Resolve(GroupKind.Character, key) is not null;
        go.Click += (_, _) => SwitchToClient(key);
        _inPlace.Add(() => go.IsEnabled = _groups.Resolve(GroupKind.Character, key) is not null);
        // The groups it stands in, as a pilot's page has them (28.12): it could be
        // put into a group and taken out only in the tree.
        var holders = _config.CharacterGroups.Where(g => g.Holds(key)).ToList();
        return new View(head, new UIElement[]
        {
            Ui.PaneBlock(L.T("GroupAccountPilots"), members, id: "block.account-pilots"),
            PreviewBlock(key),
            PilotGroupsBlock(key, holders),
        }, Foot("", go));
    }
}
