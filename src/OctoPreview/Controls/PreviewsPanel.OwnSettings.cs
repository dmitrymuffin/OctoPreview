using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using OctoPreview.Config;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// "Own settings" on the page of all previews: every group, account and pilot
/// whose previews differ from everybody's, and in what.
///
/// The look is set at four levels - everybody, a group, an account, a pilot -
/// and the question "why does this preview look like that" used to mean
/// opening pages until one of them answered. Here the answer is one list:
/// what is set for everybody is on this page, and everything that departs
/// from it is named on it. A name opens its page; the cross gives everything
/// of theirs back - after a yes in the row itself, as a group asks before it
/// is deleted (28.12: it used to go at the press).
/// </summary>
public sealed partial class PreviewsPanel
{
    /// <summary>One thing somebody has of their own: its words, and its colour when it is one.</summary>
    internal readonly record struct OwnThing(string Text, Color? Dot = null);

    /// <summary>Somebody with a look of their own: who, what, how to open their page and how to give it all back.</summary>
    internal sealed record OwnEntry(string Kind, string Key, string Title, IReadOnlyList<OwnThing> Has, Action Open, Action Drop);

    /// <summary>Everybody with something of their own: groups, then accounts, then pilots - the order the levels win in, weakest last read first.</summary>
    internal List<OwnEntry> OwnEntries()
    {
        var found = new List<OwnEntry>();

        foreach (var group in _config.CharacterGroups)
        {
            var has = new List<OwnThing>();
            if (ColourText.Parse(_config.GroupFrameColour(group)) is { } frame) has.Add(new OwnThing(L.T("BackdropLower"), frame));
            if (ColourText.Parse(_config.GroupActiveColour(group)) is { } ring) has.Add(new OwnThing(L.T("OwnRing"), ring));
            if (has.Count == 0) continue;

            found.Add(new OwnEntry("group", group.Id, L.Named(group.Name), has, () => PickGroup(group), () =>
            {
                _config.SetGroupFrameColour(group, "");
                _config.SetGroupActiveColour(group, "");
                GroupsEdited();
            }));
        }

        foreach (var account in _config.Accounts().OrderBy(AccountTitle, StringComparer.CurrentCultureIgnoreCase))
            if (Entry(account) is { } entry) found.Add(entry);

        var pilots = _config.KnownCharacters
            .Concat(_config.Placements.Keys)
            .Concat(_config.ClientFrameColours.Keys)
            .Concat(_config.ClientActiveColours.Keys)
            .Where(key => key.Length > 0 && !AppConfig.IsAccount(key))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(key => key, StringComparer.CurrentCultureIgnoreCase);
        foreach (var pilot in pilots)
            if (Entry(pilot) is { } entry) found.Add(entry);

        return found;
    }

    /// <summary>What a pilot or an account has of their own; null when nothing.</summary>
    private OwnEntry? Entry(string slot)
    {
        var account = AppConfig.IsAccount(slot);
        var shared = account ? null : _config.SharedPlacementKey(slot);
        var apart = !account && _previews.OverridesAccountPosition(slot);
        var placed = shared is null ? _previews.HasOwnPlace(slot) : apart;

        var has = new List<OwnThing>();
        if (_previews.OwnPreviewLabel(slot) is { } label && !string.IsNullOrWhiteSpace(label)) has.Add(new OwnThing(L.T("OwnLabel", label)));
        if (_previews.HasOwnEditorScale(slot)) has.Add(new OwnThing(L.T("OwnSize", _previews.EffectiveScale(slot).ToString(CultureInfo.CurrentCulture))));
        if (placed) has.Add(new OwnThing(L.T("PlaceOwn")));
        if (_previews.Colours.OwnFrame(slot) is { } frame) has.Add(new OwnThing(L.T("BackdropLower"), frame));
        if (_previews.Colours.OwnActive(slot) is { } ring) has.Add(new OwnThing(L.T("OwnRing"), ring));
        if (has.Count == 0) return null;

        return new OwnEntry(account ? "account" : "pilot", slot, account ? AccountTitle(slot) : slot, has,
            () => { if (account) PickAccount(slot); else PickPilot(slot); },
            () =>
            {
                _previews.SetClientLabel(slot, null);
                if (_previews.HasOwnEditorScale(slot)) _previews.SetEditorScale(slot, null);
                _previews.SetClientFrameColour(slot, null);
                _previews.SetClientActiveColour(slot, null);

                // The place last, and by its own rule: a pilot standing apart from
                // the account goes back to it; anybody else goes back into the stack.
                if (apart) _previews.SetPilotPositionOverride(slot, false);
                else if (shared is null && _previews.HasOwnPlace(slot)) _previews.ReturnToStack(slot);
            });
    }

    /// <summary>What the list says, for the page to know when to build it again.</summary>
    private string OwnSignature() => string.Join(";", OwnEntries().Select(entry =>
        entry.Kind + entry.Key + entry.Title + ":" + string.Join(",", entry.Has.Select(thing => thing.Text + thing.Dot))));

    private UIElement OwnSettingsBlock()
    {
        var body = new StackPanel();
        var entries = OwnEntries();

        if (entries.Count == 0)
        {
            var none = new TextBlock
            {
                Text = L.T("OwnSettingsNone"),
                Foreground = Ui.Sub,
                FontSize = Ui.CaptionSize,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 4),
            };
            AutomationProperties.SetAutomationId(none, "own.none");
            body.Children.Add(none);
        }

        foreach (var entry in entries)
        {
            var line = new Grid { MinHeight = 36 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Who: the name opens their page, where each thing can be changed or given back on its own.
            var name = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 190 };
            name.Inlines.Add(new System.Windows.Documents.Run(entry.Title) { Foreground = Ui.Ink, FontSize = Ui.BodySize, FontWeight = FontWeights.SemiBold });
            name.Inlines.Add(new System.Windows.Documents.Run("   " + L.T("OwnKind." + entry.Kind)) { Foreground = Ui.Faint, FontSize = Ui.CaptionSize });
            var open = Ui.Bare(name, "own.open", entry.Title);
            open.HorizontalAlignment = HorizontalAlignment.Left;
            open.Click += (_, _) => entry.Open();
            line.Children.Add(open);

            var things = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Ui.Gap2, 3, 0, 3) };
            foreach (var thing in entry.Has) things.Children.Add(Thing(thing));
            Grid.SetColumn(things, 1);
            line.Children.Add(things);

            var cross = Ui.Glyph("\uE711", 10, Ui.Faint);
            var drop = Ui.Bare(cross, "own.drop", L.T("OwnDrop", entry.Title));
            drop.Padding = new Thickness(Ui.Gap2, 6, 4, 6);
            drop.Margin = new Thickness(Ui.Gap1, 0, 0, 0);
            Grid.SetColumn(drop, 2);
            line.Children.Add(drop);

            // The question, in the row: what they have gives way to it, and comes back on "Cancel".
            var yes = Ui.Dangerous(Ui.SmallButton(L.T("OwnDropYes")));
            AutomationProperties.SetAutomationId(yes, "own.drop-yes");
            yes.Margin = new Thickness(Ui.Gap2, 0, 0, 0);
            var no = Ui.SmallButton(L.T("Cancel"));
            AutomationProperties.SetAutomationId(no, "own.drop-no");
            no.Margin = new Thickness(Ui.Gap1 + 2, 0, 0, 0);
            var ask = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            ask.Children.Add(new TextBlock { Text = L.T("OwnDropAsk"), Foreground = Ui.Ink, FontSize = Ui.CaptionSize, VerticalAlignment = VerticalAlignment.Center });
            ask.Children.Add(yes);
            ask.Children.Add(no);
            Grid.SetColumn(ask, 1);
            Grid.SetColumnSpan(ask, 2);
            line.Children.Add(ask);

            void Asking(bool on)
            {
                things.Visibility = drop.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
                ask.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            }
            drop.Click += (_, _) => Asking(true);
            no.Click += (_, _) => Asking(false);
            yes.Click += (_, _) =>
            {
                Did("own", $"everything of {entry.Kind} '{entry.Title}' given back: {string.Join(", ", entry.Has.Select(thing => thing.Text))}");
                entry.Drop();
                _save();
                Changed?.Invoke();
                ShowInspector(fromTop: false);
            };

            var row = new Border { Child = line, BorderBrush = Ui.Hairline, BorderThickness = new Thickness(0, 0, 0, entry == entries[^1] ? 0 : 1) };
            AutomationProperties.SetAutomationId(row, "own.row");
            AutomationProperties.SetName(row, entry.Title + ": " + string.Join(", ", entry.Has.Select(thing => thing.Text)));
            body.Children.Add(row);
        }

        return Ui.PaneBlock(L.T("OwnSettings"), body, id: "block.own");
    }

    /// <summary>One thing of somebody's own, as a chip: its words, and its colour when it is one - a ring for "none".</summary>
    private static Border Thing(OwnThing thing)
    {
        var inside = new StackPanel { Orientation = Orientation.Horizontal };
        inside.Children.Add(new TextBlock { Text = thing.Text, FontSize = Ui.CaptionSize, Foreground = Ui.Ink, VerticalAlignment = VerticalAlignment.Center });
        if (thing.Dot is { } colour)
            inside.Children.Add(new Ellipse
            {
                Width = 10, Height = 10,
                Fill = colour.A > 0 ? Ui.Frozen(Color.FromRgb(colour.R, colour.G, colour.B)) : Brushes.Transparent,
                Stroke = colour.A > 0 ? null : Ui.Sub,
                StrokeThickness = 1,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });

        return new Border
        {
            Child = inside,
            Background = Ui.FaceWash,
            BorderBrush = Ui.FaceEdge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(6, 2, 0, 2),
        };
    }
}
