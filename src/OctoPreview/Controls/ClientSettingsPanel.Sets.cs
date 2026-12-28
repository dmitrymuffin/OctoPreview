using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OctoPreview.ClientSettings;
using OctoPreview.Config;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// The player's sets on the page (see <see cref="LayoutSets"/>). A row of chips
/// over the steps says whose page this is: "all pilots", where anybody is
/// copied to anybody, or one set, where the steps show that set's pilots and
/// nobody else - so what is done in a set cannot reach another one.
/// </summary>
public sealed partial class ClientSettingsPanel
{
    /// <summary>The set that is open, by id; null is "all pilots".</summary>
    private string? _setId;

    private LayoutSyncRule? OpenedSet => _setId is null ? null : Memory.Sets.FirstOrDefault(s => s.Id == _setId);

    /// <summary>Whether a pilot is shown: everyone, or the open set's own.</summary>
    private bool InScope(long pilot) => OpenedSet is not { } set || LayoutSets.Members(set).Contains(pilot);

    /// <summary>Opens a set, or "all pilots" with null: its profile, its source, and all its pilots ticked.</summary>
    internal void OpenSet(string? id)
    {
        _setId = Memory.Sets.Any(s => s.Id == id) ? id : null;
        _reference = null;
        _pilots.Clear();
        _toldWho = false;
        Say("", bad: false);

        if (OpenedSet is { } set)
        {
            _source = _real.FirstOrDefault(p => p.Key == set.SourceProfile) ?? _real.FirstOrDefault();
            _target = _real.FirstOrDefault(p => p.Key == LayoutSets.TargetOf(set)) ?? _source;
            if (long.TryParse(set.Reference, out var source)) _reference = source;
            TickTheSet(set);
        }
        else if (!IsPack(_source) && _real.Count > 0)
        {
            _source = _real.FirstOrDefault(p => p.Key == Memory.LastProfile) ?? _real[0];
            _target = _real.FirstOrDefault(p => p.Key == Memory.LastTarget) ?? _source;
        }

        KeepChoicesThatStillExist();
        Rebuild();
    }

    /// <summary>Every pilot of the set but those keeping a layout of their own: those are written over only when ticked by hand.</summary>
    private void TickTheSet(LayoutSyncRule set)
    {
        _pilots.Clear();
        foreach (var pilot in LayoutSets.Members(set).Where(id => !set.Own.Contains(id.ToString())))
            if (_target?.Characters.Any(c => c.Id == pilot) == true && !IsReferenceHere(pilot)) _pilots.Add(pilot);
    }

    /// <summary>The chips over the steps. Nothing while there are no sets: a row of one chip says nothing.</summary>
    private void FillSetBar()
    {
        if (!_ready || Memory.Sets.Count == 0) return;

        var bar = Ui.Row();
        bar.Margin = new Thickness(0, 0, 0, 6);

        void Chip(string text, string id, string? set)
        {
            var chip = Ui.Chip(text, _setId == set);
            AutomationProperties.SetAutomationId(chip, id);
            chip.Margin = new Thickness(0, 0, 6, 6);
            chip.Click += (_, _) => OpenSet(set);
            bar.Children.Add(chip);
        }

        Chip(L.T("ClientSettingsAllPilots"), "cs.set.all", null);
        foreach (var set in Memory.Sets) Chip(set.Name, "cs.set." + set.Id, set.Id);
        _head.Children.Add(bar);
    }

    /// <summary>The card under "what will happen": the open set, or how to make one.</summary>
    private StackPanel SetBody() => OpenedSet is { } set ? SetCard(set) : NewSetCard();

    private StackPanel NewSetCard()
    {
        var body = StepHead(L.T("ClientSettingsSets"));
        body.Children.Add(Ui.Hint(L.T("ClientSettingsSetsLine"), top: 6));

        _remember = Ui.SmallButton(L.T("ClientSettingsSetNew"));
        AutomationProperties.SetAutomationId(_remember, "cs.set.new");
        _remember.Margin = new Thickness(0, 8, 0, 0);
        _remember.HorizontalAlignment = HorizontalAlignment.Left;
        _remember.Click += (_, _) => NewSet();
        body.Children.Add(_remember);
        return body;
    }

    /// <summary>A set out of what is chosen in the steps: the same source, the same ticks.</summary>
    private void NewSet()
    {
        if (_source is null || _target is null || IsPack(_source) || _reference is not { } source || _pilots.Count == 0) return;

        var number = Memory.Sets.Count + 1;
        while (Memory.Sets.Any(s => s.Name == L.T("ClientSettingsSetName", number))) number++;

        var made = LayoutSets.Create(Memory, L.T("ClientSettingsSetName", number), _source.Key, _target.Key,
            source, _target.Characters.Select(c => c.Id).Where(_pilots.Contains).ToList(), out var left);
        _save();

        OpenSet(made.Id);
        if (left.Count == 0) return;
        Say(L.T("ClientSettingsSetTaken", NamesOf(left)), bad: false);
        Rebuild();
    }

    private StackPanel SetCard(LayoutSyncRule set)
    {
        var body = StepHead(L.T("ClientSettingsSet"));

        Button Small(string text, string id, Action click, double top = 8)
        {
            var button = Ui.SmallButton(text);
            AutomationProperties.SetAutomationId(button, id);
            button.Margin = new Thickness(0, top, 0, 0);
            button.HorizontalAlignment = HorizontalAlignment.Left;
            button.Click += (_, _) => click();
            body.Children.Add(button);
            return button;
        }

        var name = Ui.Field(set.Name, 240);
        AutomationProperties.SetAutomationId(name, "cs.set.name");
        AutomationProperties.SetName(name, L.T("ClientSettingsSetNameField"));
        name.Margin = new Thickness(0, 10, 0, 0);
        name.HorizontalAlignment = HorizontalAlignment.Left;
        name.TextChanged += (_, _) =>
        {
            if (name.Text.Trim().Length == 0) return;
            set.Name = name.Text.Trim();
            _save();
        };
        // The chip over the steps takes the new name in place: a rebuild here
        // would take away the button being pressed.
        name.LostFocus += (_, _) =>
        {
            name.Text = set.Name;
            foreach (var chip in _head.Children.OfType<WrapPanel>().SelectMany(p => p.Children.OfType<CheckBox>()))
                if (AutomationProperties.GetAutomationId(chip) == "cs.set." + set.Id) chip.Content = set.Name;
        };
        body.Children.Add(name);

        var lines = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var auto = Ui.SettingSwitch(L.T("ClientSettingsAutoTitleLong"), set.Enabled);
        AutomationProperties.SetAutomationId(auto, "cs.auto");
        auto.IsEnabled = LayoutSets.Complete(set);
        auto.Checked += (_, _) => { set.Enabled = true; _save(); UpdateSummary(); };
        auto.Unchecked += (_, _) => { set.Enabled = false; _save(); UpdateSummary(); };
        lines.Children.Add(Ui.SettingLine(L.T("ClientSettingsAutoTitleLong"), L.T("ClientSettingsAutoLine"), auto, first: true));
        body.Children.Add(lines);

        var has = long.TryParse(set.Reference, out var source);
        var who = Ui.Hint(has ? L.T("ClientSettingsSetSource", NameOf(source)) : L.T("ClientSettingsSetNoSource"), top: 8);
        who.Foreground = has ? Ui.Ink : Ui.Ailing;
        body.Children.Add(who);

        // Another pilot picked in the first step: theirs to become the set's
        // source without copying anything - after a copy they are it anyway.
        if (_reference is { } picked && !IsPack(_source) && picked.ToString() != set.Reference)
            Small(L.T("ClientSettingsSetLead", NameOf(picked)), "cs.set.lead", () => { LayoutSets.Lead(set, picked); _save(); Rebuild(); });

        if (set.Own.Count > 0)
        {
            body.Children.Add(Ui.Hint(L.T("ClientSettingsSetOwn", Few(set.Own.Where(id => long.TryParse(id, out _)).Select(id => NameOf(long.Parse(id))).ToList())), top: 8));
            Small(L.T("ClientSettingsSetOwnBack"), "cs.set.own", () => { set.Own.Clear(); _save(); Rebuild(); });
        }

        if (set.LastRun.Length > 0) body.Children.Add(Ui.Hint(L.T("ClientSettingsAutoLast", set.LastRun), top: 8));

        Small(L.T("ClientSettingsSetDelete"), "cs.set.delete", () =>
        {
            if (MessageBox.Show(L.T("ClientSettingsSetDeleteConfirm", set.Name), L.T("ClientSettingsConfirmTitle"),
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                DeleteSet(set);
        }, top: 12);
        return body;
    }

    /// <summary>Forgets a set. Its pilots' files are not touched. Internal so a test can do it without the question.</summary>
    internal void DeleteSet(LayoutSyncRule set)
    {
        Memory.Sets.Remove(set);
        Diagnostics.DevLog.Note("transfer", $"set '{set.Name}': deleted");
        _save();
        OpenSet(null);
    }

    /// <summary>A pilot's set, in their "···" menu: none, or any of this profile's.</summary>
    private void AddSetItems(ContextMenu menu, long pilot)
    {
        if (_target is null || _target.Characters.All(c => c.Id != pilot)) return;
        var sets = Memory.Sets.Where(s => LayoutSets.TargetOf(s) == _target.Key).ToList();
        if (sets.Count == 0) return;

        menu.Items.Add(new MenuItem { Header = L.T("ClientSettingsSet"), IsEnabled = false, Foreground = Ui.Faint });
        var now = LayoutSets.Of(Memory, _target.Key, pilot);
        foreach (var set in new LayoutSyncRule?[] { null }.Concat(sets))
        {
            var item = new MenuItem
            {
                Header = set?.Name ?? L.T("ClientSettingsSetNone"),
                IsCheckable = true,
                IsChecked = ReferenceEquals(set, now),
                Foreground = Ui.Ink,
            };
            item.Click += (_, _) => PutInSet(pilot, set);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
    }

    internal void PutInSet(long pilot, LayoutSyncRule? set)
    {
        if (_target is null) return;
        LayoutSets.Assign(Memory, _target.Key, pilot, set);
        if (!InScope(pilot)) _pilots.Remove(pilot);
        _save();
        Rebuild();
    }

    private static string NamesOf(IEnumerable<LayoutSyncRule> sets) => string.Join(", ", sets.Select(s => s.Name));

    // ---- sets and what is copied by hand ---------------------------------------------

    /// <summary>
    /// The automatic sets that would lay their own layout over the pilots of
    /// this transfer, and which pilots. See <see cref="LayoutSync.Contradicted"/>.
    /// </summary>
    private List<(LayoutSyncRule Set, IReadOnlyList<long> Pilots)> Contradicted(IReadOnlyList<CopyStep> steps) =>
        Memory.Sets.Select(s => (Set: s, Pilots: LayoutSync.Contradicted(s, steps, _real)))
            .Where(c => c.Pilots.Count > 0)
            .ToList();

    /// <summary>Whether a transfer is chosen, not yet carried out, and an automatic set would undo it.</summary>
    internal bool ContradictsOrder => Memory.Sets.Any(s => s.Enabled) && Plan().Count > 0 && Contradicted(Asked()).Count > 0;

    /// <summary>What the transfer means for the sets, said before the button is pressed.</summary>
    private IEnumerable<string> SetLines(IReadOnlyList<CopyStep> asked)
    {
        if (asked.All(s => !s.Target.IsCharacter)) yield break;

        // In a set, the one copied from becomes its source: that is the set's
        // own change, and nothing in it contradicts anything.
        if (OpenedSet is { } open)
        {
            if (_reference is { } r && !IsPack(_source) && r.ToString() != open.Reference)
                yield return L.T("ClientSettingsSumSetLead", open.Name, NameOf(r));
            yield break;
        }

        foreach (var (set, pilots) in Contradicted(asked))
            yield return L.T("ClientSettingsSumSetOwn", set.Name, Few(pilots.Select(NameOf).ToList()));

        // The other way a set is touched from outside: its source is written over.
        foreach (var set in Memory.Sets.Where(s => s.Enabled && s.SourceProfile == _target?.Key))
            if (asked.Any(s => s.Target.IsCharacter && s.Target.Id.ToString() == set.Reference))
                yield return L.T("ClientSettingsSumSetSource", NameOf(long.Parse(set.Reference)), set.Name);
    }

    /// <summary>
    /// After files were written: the open set follows its new source, and in
    /// every other one the pilots just given another layout keep it. What is
    /// said about it, or nothing.
    /// </summary>
    private string SetsAfter(IReadOnlyList<CopyStep> asked, List<(LayoutSyncRule Set, IReadOnlyList<long> Pilots)> contradicted)
    {
        var written = asked.Where(s => s.Target.IsCharacter).ToList();
        if (written.Count == 0) return "";

        var said = "";
        if (OpenedSet is { } open)
        {
            if (_reference is { } source && !IsPack(_source) && source.ToString() != open.Reference)
            {
                LayoutSets.Lead(open, source);
                said = " " + L.T("ClientSettingsSetLed", open.Name, NameOf(source));
            }
        }
        else
        {
            foreach (var (set, pilots) in contradicted)
            {
                LayoutSets.KeepOwn(set, pilots);
                said += " " + L.T("ClientSettingsSetKept", set.Name, Few(pilots.Select(NameOf).ToList()));
            }
        }

        // Given the set's own layout again: no longer "their own".
        foreach (var set in Memory.Sets.Where(s => s.SourceProfile == _source?.Key && LayoutSets.TargetOf(s) == _target?.Key))
            foreach (var step in written.Where(s => s.Source.Id.ToString() == set.Reference))
                set.Own.Remove(step.Target.Id.ToString());

        _save();
        return said;
    }
}
