using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using OctoPreview.Alerts;
using OctoPreview.Config;
using OctoPreview.Localization;
using OctoPreview.Logs;
using OctoPreview.Preview;

namespace OctoPreview.Controls;

/// <summary>
/// The notifications page: what to look at on the left, its settings on the right.
///
/// The left column is the rules. What is not a rule - the general settings,
/// with the current-system label among them, and the DPS meter - is opened from
/// the page's head, beside the two switches for everything: notifications on
/// or off, and their sound (see AlertsPanel.Head.cs). The right column shows the
/// settings of whichever was picked last, and only those.
///
/// It used to show the three general blocks above the rule on every pick. They
/// read as a header there rather than as a scope of their own, so a rule's
/// settings - the thing the page is opened for nine times in ten - began a
/// screen down, under switches that had nothing to do with it. The previews
/// page had the same fault and was cured the same way: one scope on screen at
/// a time. The scopes that are not rules sat as two pinned rows above the list
/// until 08.11; the owner moved them up into the head, with the master switch.
///
/// A rule's dozen settings are three questions - when does it fire, what does
/// it sound like, what does it look like - and are three blocks, so the eye
/// lands on the one it came for. Nothing was taken away to get here: every
/// switch, number and button of the old page is on the new one.
///
/// The feed is folded away at the bottom - it is a record, not a setting.
/// </summary>
public sealed partial class AlertsPanel : ScopePage
{
    /// <summary>What the right column is showing.</summary>
    private enum Scope { General, Meter, Rule }

    private readonly AppConfig _config;
    private readonly Action _save;
    private readonly Action _applyWatch;
    private readonly Action<string[]> _demo;
    private readonly MeterFeeder? _feeder;
    private readonly Func<IReadOnlyList<string>> _pilots;
    private readonly Func<IReadOnlyList<string>> _channels;

    private readonly Dictionary<AlertRule, Ui.ListRow> _rows = new();

    private readonly UIElement _watchBlock;
    private readonly UIElement _systemBlock;
    private readonly UIElement _meterBlock;
    private readonly UIElement _meterTryBlock;

    /// <summary>The picked rule's three blocks, rebuilt on every pick.</summary>
    private readonly StackPanel _ruleBlocks = new();

    private readonly FrameworkElement _feed;
    private readonly Button _feedToggle = Ui.Button("");
    private readonly Border _feedPanel;

    private Scope _scope = Scope.Rule;
    private AlertRule? _picked;

    /// <summary>The rules by subject, each in the order it interrupts.</summary>
    private static readonly (string Caption, string[] Kinds)[] Groups =
    {
        ("AlertGroupCombat", new[]
        {
            AlertEngine.TackleScram, AlertEngine.TacklePoint, AlertEngine.DamageInPvp, AlertEngine.DamageInPve, nameof(EventKind.RemoteRepairReceived),
            nameof(EventKind.CapTransferReceived),
            nameof(EventKind.Jammed), nameof(EventKind.TargetLocksBroken), nameof(EventKind.JamByUs), nameof(EventKind.CapDrainedFromUs),
            nameof(EventKind.NotShooting),
        }),
        ("AlertGroupMining", new[] { nameof(EventKind.HoldFull), nameof(EventKind.Depleted) }),
        ("AlertGroupSpace",  new[] { nameof(EventKind.Intel), nameof(EventKind.Decloak), nameof(EventKind.WormholeCollapsed) }),
        ("AlertGroupLink",   new[] { nameof(EventKind.Disconnect) }),
    };

    /// <param name="feeder">Feeds the meter made-up numbers to tune it by; null leaves the "try it" block out.</param>
    /// <param name="pilots">Who is in a client right now, for the feeder to aim at.</param>
    /// <param name="channels">The chat channels the game has logged lately, for the intel rule to pick from; null offers only the ones already picked.</param>
    public AlertsPanel(AppConfig config, Action save, Action applyWatch,
                       Action<string[]> demo, FrameworkElement feed,
                       MeterFeeder? feeder = null, Func<IReadOnlyList<string>>? pilots = null,
                       Clients.EveImages? icons = null, Func<IReadOnlyList<string>>? channels = null)
        : base(listWidth: 300, board: null)
    {
        _channels = channels ?? (() => Array.Empty<string>());
        _icons = icons;
        _config = config;
        _save = save;
        _applyWatch = applyWatch;
        _demo = demo;
        _feed = feed;
        _feeder = feeder;
        _pilots = pilots ?? (() => Array.Empty<string>());

        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // the feed, when unfolded

        // What is not a rule opens from the head, with the two switches for everything.
        _head = BuildHead();

        // Under the list - at the very bottom of the column, where a thing you
        // reach for once in a while belongs - the feed's switch.
        _feedToggle.Margin = new Thickness(0, 8, 0, 0);
        _feedToggle.HorizontalAlignment = HorizontalAlignment.Left;
        _feedToggle.Click += (_, _) => { _config.ShowAlertFeed = !_config.ShowAlertFeed; _save(); ApplyFeed(); };
        ListFoot.Child = _feedToggle;

        _watchBlock = BuildWatchBlock();
        _pictureBlock = BuildPictureBlock();
        _systemBlock = BuildSystemBlock();
        _meterBlock = BuildMeterBlock();
        _meterTryBlock = BuildMeterTryBlock();

        // Built once and switched between, so the page keeps its shape.
        Blocks.MaxWidth = 1080;
        Blocks.HorizontalAlignment = HorizontalAlignment.Stretch;
        Blocks.Children.Add(Ui.Pair((FrameworkElement)_watchBlock, (FrameworkElement)_pictureBlock));
        Blocks.Children.Add(_systemBlock);
        Blocks.Children.Add(_meterBlock);
        Blocks.Children.Add(_meterTryBlock);
        Blocks.Children.Add(_ruleBlocks);

        // The feed is a panel at the right that comes out over the page and goes
        // back - a table across the foot of the page took a fifth of it from
        // every rule, for something looked at once in a while.
        var title = new TextBlock { Text = L.T("FeedTitle"), Foreground = Ui.Ink, FontSize = Ui.HeadingSize, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var close = Ui.Cross(Ui.Sub, () => { _config.ShowAlertFeed = false; _save(); ApplyFeed(); }, fontSize: 16);
        var head = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, Ui.Gap2) };
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(title);
        var inside = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(head, Dock.Top);
        inside.Children.Add(head);
        var empty = Ui.Hint(L.T("FeedEmpty"), top: Ui.Gap1);
        DockPanel.SetDock(empty, Dock.Top);
        inside.Children.Add(empty);
        inside.Children.Add(_feed);
        if (_feed is ItemsControl items)
        {
            void Empty() => empty.Visibility = items.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ((System.Collections.Specialized.INotifyCollectionChanged)items.Items).CollectionChanged += (_, _) => Empty();
            Empty();
        }
        _feedPanel = new Border
        {
            Child = inside,
            Width = 380,
            HorizontalAlignment = HorizontalAlignment.Right,
            Background = Ui.PageFill,
            BorderBrush = Ui.BlockEdge,
            BorderThickness = new Thickness(1, 0, 0, 0),
            Padding = new Thickness(Ui.Gap4, Ui.Gap3, Ui.Gap3, Ui.Gap3),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 0, Opacity = 0.5, Color = Colors.Black },
        };
        AutomationProperties.SetAutomationId(_feedPanel, "alert.feed");
        SetColumn(_feedPanel, 0);
        SetColumnSpan(_feedPanel, ColumnDefinitions.Count);
        SetRow(_feedPanel, 0);
        SetRowSpan(_feedPanel, RowDefinitions.Count);
        Panel.SetZIndex(_feedPanel, 50);
        Children.Add(_feedPanel);
        ApplyFeed();

        FillList();
        Pick(_config.Alerts.FirstOrDefault());
    }

    private void ApplyFeed()
    {
        var open = _config.ShowAlertFeed;
        _feedPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        _feedToggle.Content = L.T(open ? "FeedHide" : "FeedShow");
    }

    /// <summary>Dims what depends on the tail while the tail is off.</summary>
    public void SetWatching(bool on)
    {
        PaintHead();
        foreach (var element in new FrameworkElement[] { List, _ruleBlocks })
        {
            element.IsEnabled = on;
            element.Opacity = on ? 1 : 0.45;
        }
    }

    // ---- the list ------------------------------------------------------------

    private void FillList()
    {
        List.Children.Clear();
        _rows.Clear();
        _rowParts.Clear();

        var placed = new HashSet<AlertRule>();
        var first = true;

        foreach (var (caption, kinds) in Groups)
        {
            var rules = kinds
                .Select(k => _config.Alerts.FirstOrDefault(r => string.Equals(r.Kind, k, StringComparison.OrdinalIgnoreCase)))
                .Where(r => r is not null)
                .Select(r => r!)
                .ToList();
            if (rules.Count == 0) continue;

            List.Children.Add(Ui.ListSection(L.T(caption), first));
            first = false;
            foreach (var rule in rules) { List.Children.Add(Row(rule)); placed.Add(rule); }
        }

        var rest = _config.Alerts.Where(r => !placed.Contains(r)).ToList();
        if (rest.Count > 0)
        {
            List.Children.Add(Ui.ListSection(L.T("AlertGroupOther"), first));
            foreach (var rule in rest) List.Children.Add(Row(rule));
        }
    }

    /// <summary>The modules' pictures for the rules' icons; null in a test, and then the drawn icons stand in.</summary>
    private readonly Clients.EveImages? _icons;

    /// <summary>Each rule's icon and switch, so a flip anywhere - here or in the rule's own settings - shows in the row.</summary>
    private readonly Dictionary<AlertRule, (FrameworkElement Icon, CheckBox Switch)> _rowParts = new();

    /// <summary>
    /// A rule in the list: its module's icon with the way it goes, its name, what
    /// it does in a word or two, and a switch for whether it works at all. A rule
    /// that is off is dimmed, icon and name.
    /// </summary>
    private UIElement Row(AlertRule rule)
    {
        var icon = RuleIcons.Build(rule.Kind, _icons);
        var flip = Ui.Switch(rule.Enabled, on =>
        {
            rule.Enabled = on;
            _save();
            if (ReferenceEquals(rule, _picked)) FillRule();   // its own "on" box follows
            Paint();
        });
        AutomationProperties.SetAutomationId(flip, "alert.switch." + rule.Kind);

        var row = Ui.IconItem(KindCaption(rule.Kind), () => Pick(rule), icon, Meta(rule), flip);
        _rows[rule] = row;
        _rowParts[rule] = (icon, flip);
        return row.Root;
    }

    /// <summary>What a row says after the name: what the rule does, in a word or two.</summary>
    private static string Meta(AlertRule rule)
    {
        if (!rule.Enabled) return L.T("RuleOff");
        var bits = new List<string>();
        if (rule.Sound) bits.Add(L.T("AlertSound"));
        if (rule.Look.Fill || rule.Look.Overlay) bits.Add(L.T("LookFill"));
        return string.Join(" · ", bits);
    }

    private void Paint()
    {
        foreach (var (rule, row) in _rows)
        {
            row.Paint(_scope == Scope.Rule && ReferenceEquals(rule, _picked));
            if (row.Lamp is not null) row.Lamp.Fill = rule.Enabled ? Ui.Live : Ui.Sleeping;
            // A rule says what it does on its second line; the end of the row is its switch.
            row.Meta.Text = _rowParts.ContainsKey(rule) ? "" : Meta(rule);
            if (row.Sub is not null) row.Sub.Text = Meta(rule);

            if (_rowParts.TryGetValue(rule, out var parts))
            {
                parts.Icon.Opacity = rule.Enabled ? 1 : 0.4;
                row.Name.Foreground = rule.Enabled ? Ui.Ink : Ui.Sub;
                if (parts.Switch.IsChecked != rule.Enabled) parts.Switch.IsChecked = rule.Enabled;
            }
        }

        PaintHead();

        ShowScope();
    }

    /// <summary>
    /// Shows the blocks the pick asks for. The general ones are built once and
    /// switched between here rather than added and removed.
    /// </summary>
    private void ShowScope()
    {
        static Visibility When(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

        _watchBlock.Visibility = When(_scope == Scope.General);
        _pictureBlock.Visibility = When(_scope == Scope.General);
        _systemBlock.Visibility = When(_scope == Scope.General);
        _meterBlock.Visibility = When(_scope == Scope.Meter);
        _meterTryBlock.Visibility = When(_scope == Scope.Meter);
        _ruleBlocks.Visibility = When(_scope == Scope.Rule);
    }

    private void PickScope(Scope scope)
    {
        _scope = scope;
        Paint();
        Reveal();
    }

    private void Pick(AlertRule? rule)
    {
        _picked = rule;
        _scope = rule is null ? Scope.General : Scope.Rule;
        FillRule();
        Paint();
        Reveal();
    }

    // ---- the chosen rule ----------------------------------------------------------

    /// <summary>
    /// What the intel rule listens to: the channels, picked from the ones the
    /// game has logged lately, and the systems, typed. Owner 15.12: the
    /// channel from a list, the systems as simple as it gets.
    /// </summary>
    private void IntelLines(Panel body, AlertRule rule)
    {
        // The ones already picked first - a channel not logged this month is
        // still the player's choice and must be there to un-pick.
        var picked = rule.Channels ?? new List<string>();
        var offered = picked.Concat(_channels().Where(c => !picked.Contains(c, StringComparer.Ordinal))).ToList();

        var chips = new List<CheckBox>();
        foreach (var channel in offered)
        {
            var chip = Ui.Chip(channel, picked.Contains(channel, StringComparer.Ordinal));
            AutomationProperties.SetAutomationId(chip, "intel.channel." + channel);
            void Set(bool on)
            {
                var now = rule.Channels ??= new List<string>();
                now.RemoveAll(c => string.Equals(c, channel, StringComparison.Ordinal));
                if (on) now.Add(channel);
                _save();
                _applyWatch();
            }
            chip.Checked += (_, _) => Set(true);
            chip.Unchecked += (_, _) => Set(false);
            chips.Add(chip);
        }

        body.Children.Add(chips.Count > 0
            ? Ui.SettingLine(L.T("IntelChannelsTitle"), L.T("IntelChannelsLine"), Ui.Chips(chips.ToArray()))
            : Ui.SettingLine(L.T("IntelChannelsTitle"), L.T("IntelNoChannels"), new TextBlock()));

        var systems = Ui.Field(IntelMatch.Show(rule.Systems), 280);
        AutomationProperties.SetAutomationId(systems, "intel.systems");
        systems.TextChanged += (_, _) =>
        {
            rule.Systems = IntelMatch.Parse(systems.Text);
            _save();
            _applyWatch();
        };
        // The list as the rule holds it, once the typing is over: upper case, each once.
        systems.LostFocus += (_, _) =>
        {
            var tidy = IntelMatch.Show(rule.Systems);
            if (systems.Text != tidy) systems.Text = tidy;
        };
        body.Children.Add(Ui.SettingLine(L.T("IntelSystemsTitle"), L.T("IntelSystemsLine"), systems));

        var near = Ui.SettingSwitch(L.T("IntelNearTitle"), rule.NearSpelling ?? true);
        near.Checked += (_, _) => { rule.NearSpelling = true; _save(); };
        near.Unchecked += (_, _) => { rule.NearSpelling = false; _save(); };
        body.Children.Add(Ui.SettingLine(L.T("IntelNearTitle"), L.T("IntelNearLine"), near));

        var clear = Ui.SettingSwitch(L.T("IntelClearTitle"), rule.IgnoreClear ?? true);
        clear.Checked += (_, _) => { rule.IgnoreClear = true; _save(); };
        clear.Unchecked += (_, _) => { rule.IgnoreClear = false; _save(); };
        body.Children.Add(Ui.SettingLine(L.T("IntelClearTitle"), (string?)null, clear));

        var own = Ui.SettingSwitch(L.T("IntelOwnTitle"), rule.OwnPilots ?? false);
        own.Checked += (_, _) => { rule.OwnPilots = true; _save(); };
        own.Unchecked += (_, _) => { rule.OwnPilots = false; _save(); };
        body.Children.Add(Ui.SettingLine(L.T("IntelOwnTitle"), L.T("IntelOwnLine"), own));
    }

    private void FillRule()
    {
        _ruleBlocks.Children.Clear();
        if (_picked is not { } rule) return;

        var disconnect = string.Equals(rule.Kind, nameof(EventKind.Disconnect), StringComparison.OrdinalIgnoreCase);
        var damage = string.Equals(rule.Kind, AlertEngine.DamageInPvp, StringComparison.OrdinalIgnoreCase)
                  || string.Equals(rule.Kind, AlertEngine.DamageInPve, StringComparison.OrdinalIgnoreCase);
        var neut = string.Equals(rule.Kind, nameof(EventKind.CapDrainedFromUs), StringComparison.OrdinalIgnoreCase);
        var notShooting = string.Equals(rule.Kind, nameof(EventKind.NotShooting), StringComparison.OrdinalIgnoreCase);
        var intel = string.Equals(rule.Kind, IntelWatch.Rule, StringComparison.OrdinalIgnoreCase);

        CheckBox Flag(Panel host, string caption, bool value, Action<bool> set)
        {
            var box = Ui.Chip(caption, value);
            box.Checked   += (_, _) => { set(true);  _save(); Paint(); };
            box.Unchecked += (_, _) => { set(false); _save(); Paint(); };
            host.Children.Add(box);
            return box;
        }

        Border? ruleBlock = null;

        // ---- when it fires -----------------------------------------------------
        {
            var body = Ui.Body();

            CheckBox Switch(string name, bool value, Action<bool> set)
            {
                var box = Ui.SettingSwitch(name, value);
                box.Checked   += (_, _) => { set(true);  _save(); Paint(); };
                box.Unchecked += (_, _) => { set(false); _save(); Paint(); };
                return box;
            }

            body.Children.Add(Ui.SettingLine(L.T("RuleOnTitle"), (string?)null,
                Switch(L.T("RuleOnTitle"), rule.Enabled, v => rule.Enabled = v), first: true));

            // The one rule that is not a line of the log: say what lights it.
            if (notShooting) body.Children.Add(Ui.Hint(L.T("NotShootingHint")));
            if (intel) body.Children.Add(Ui.Hint(L.T("IntelHint")));

            // What happens on the client already in front, as one choice. It was
            // two ticks, "silent on" and "don't show on", side by side - two
            // negatives that read alike and were set the wrong way round.
            // Not for an intel line either: it is the same line in every
            // client's log, and which client is in front has nothing to do with it.
            if (!disconnect && !intel) body.Children.Add(Ui.SettingLine(L.T("ActiveClientTitle"), (string?)null, ActiveClientBox(rule)));

            if (intel) IntelLines(body, rule);

            body.Children.Add(Ui.SettingLine(Cap(L.T("AlertCooldown")), (string?)null, Ui.NumberBox(rule.CooldownMs / 1000.0,
                v => { rule.CooldownMs = (int)Math.Round(Math.Max(0, v) * 1000); _save(); }, L.T("AlertSeconds"))));

            // The two pauses of "window not shooting": the player's, since how
            // long a window may be quiet depends on what it flies (FireWatch).
            if (notShooting)
            {
                body.Children.Add(Ui.SettingLine(L.T("NotShootingSilenceTitle"), (string?)null, Ui.NumberBox(
                    rule.SilenceSeconds ?? FireWatch.Silence.TotalSeconds,
                    v => { rule.SilenceSeconds = (int)Math.Clamp(Math.Round(v), 5, 120); _save(); }, L.T("AlertSeconds"))));
                body.Children.Add(Ui.SettingLine(L.T("NotShootingMissileTitle"), L.T("NotShootingMissileHint"), Ui.NumberBox(
                    rule.MissileSeconds ?? FireWatch.MissileFlight.TotalSeconds,
                    v => { rule.MissileSeconds = (int)Math.Clamp(Math.Round(v), 0, 60); _save(); }, L.T("AlertSeconds"))));
            }

            if (damage || neut)
            {
                // For a neut the threshold is what one cycle drains, and that is
                // what its line says.
                body.Children.Add(Ui.SettingLine(L.T("AlertMinTitle"), (string?)null,
                    Ui.NumberBox(rule.MinAmount, v => { rule.MinAmount = (int)Math.Max(0, v); _save(); }, neut ? L.T("AlertGj") : "")));
            }

            // A neut from a rat on a dread is the whole evening; from a
            // capsuleer it is the fight. The log says which.
            if (neut)
                body.Children.Add(Ui.SettingLine(L.T("AlertOnlyFromPlayersTitle"), (string?)null,
                    Switch(L.T("AlertOnlyFromPlayersTitle"), rule.OnlyFromPlayers, v => rule.OnlyFromPlayers = v)));

            ruleBlock = Ui.Block(L.T("AlertRuleSection") + ": " + KindCaption(rule.Kind), body);
        }

        // ---- what it sounds like -------------------------------------------------
        {
            var body = Ui.Body();

            var heard = Ui.SettingSwitch(L.T("AlertSoundOn"), rule.Sound);
            heard.Checked   += (_, _) => { rule.Sound = true;  _save(); Paint(); };
            heard.Unchecked += (_, _) => { rule.Sound = false; _save(); Paint(); };
            body.Children.Add(Ui.SettingLine(L.T("AlertSoundOn"), (string?)null, heard, first: true));

            // The sound: its line says which - the built-in one or the file's
            // name - and the buttons pick another, go back, and play it.
            var which = new TextBlock();
            void SayWhich() => which.Text = rule.SoundFile.Length > 0 ? System.IO.Path.GetFileName(rule.SoundFile) : L.T("AlertBuiltInSound");
            SayWhich();

            var pick = Ui.SmallButton(L.T("AlertPickSound"));
            pick.Margin = new Thickness(0);
            var clear = Ui.SmallButton(L.T("AlertClearSound"));
            clear.Margin = new Thickness(Ui.Gap1, 0, 0, 0);
            clear.Visibility = rule.SoundFile.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            pick.Click += (_, _) =>
            {
                var dialog = new Microsoft.Win32.OpenFileDialog
                {
                    Filter = L.T("AlertSoundFilter") + " (wav, mp3, wma, m4a)|*.wav;*.mp3;*.wma;*.m4a;*.aac",
                    CheckFileExists = true,
                };
                if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

                rule.SoundFile = dialog.FileName;
                _save();
                SayWhich();
                clear.Visibility = Visibility.Visible;
            };
            clear.Click += (_, _) =>
            {
                rule.SoundFile = "";
                _save();
                SayWhich();
                clear.Visibility = Visibility.Collapsed;
            };
            var test = Ui.SmallButton(L.T("AlertTest"));
            test.Margin = new Thickness(Ui.Gap1, 0, 0, 0);

            // Auditioned at the volume it will actually arrive at, master and all -
            // a test that plays louder than the alert is a test of nothing.
            test.Click += (_, _) => AlertEngine.Preview(rule, _config.AlertVolume);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(pick);
            buttons.Children.Add(clear);
            buttons.Children.Add(test);
            body.Children.Add(Ui.SettingLine(L.T("AlertSoundTitle"), which, buttons));

            body.Children.Add(Ui.SettingLine(Cap(L.T("AlertVolume")), (string?)null, Ui.NumberBox(rule.Volume,
                v => { rule.Volume = (int)Math.Clamp(v, 0, 100); _save(); }, "%")));

            // When the rule fires and what it sounds like are short, so they
            // share a line; the look under them gets the whole width.
            _ruleBlocks.Children.Add(Ui.Pair(ruleBlock!, Ui.Block(L.T("AlertSoundSection"), body)));
        }

        // ---- what it looks like --------------------------------------------------
        {
            var body = Ui.Body();
            var lookBody = body;
            var look = rule.Look;

            // The rule as it will look, playing over and over beside the choice:
            // the quickest way to know what "pulse, 40%, word at the top" means
            // is to see it.
            var preview = new AlertPreview(_pilots().FirstOrDefault() ?? Branding.DonationCharacter);
            AutomationProperties.SetAutomationId(preview, "alert.preview");
            void Replay() => preview.Show(look, AlertEngine.ColourFor(rule, Sample(rule)), Label(rule));

            // Three ready looks, and "own" when the fields below say something else.
            var presets = new StackPanel();
            presets.Children.Add(Ui.Caption(L.T("LookPreset")));
            var group = "look-preset";
            var choices = new List<(LookPreset Preset, RadioButton Choice)>();
            var syncing = false;
            var (presetPlate, presetSegments) = Ui.Segments(group,
                LookPreset.All.Select(p => (L.T(p.Name), p.Matches(look))).ToArray());
            presetPlate.Margin = new Thickness(0, Ui.Gap1, 0, 0);
            presets.Children.Add(presetPlate);
            foreach (var (preset, choice) in LookPreset.All.Zip(presetSegments))
            {
                AutomationProperties.SetAutomationId(choice, "alert." + preset.Name);
                choice.Checked += (_, _) =>
                {
                    if (syncing) return;
                    preset.ApplyTo(look);
                    _save();
                    Paint();
                    FillRule();       // the fine fields below say the new values
                };
                choices.Add((preset, choice));
            }
            // Set by hand to something none of the three is: no choice is lit,
            // and a line says where the look is set. A fourth round button that
            // could not be pressed read as an option nobody could find.
            var own = Ui.Hint(L.T("LookOwnLine"), top: 6);
            own.Visibility = LookPreset.Of(look) is null ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetAutomationId(own, "alert.own");
            presets.Children.Add(own);

            // The colour is the rule's own and no preset touches it, so it stays
            // out here with the presets rather than under "more".
            var colour = new ColourButton(inheritable: true, L.T("LookColour"));
            colour.Show(ColourText.Parse(look.Colour));
            colour.ShowInherited(AlertEngine.ColourFor(new AlertRule { Kind = rule.Kind }, Sample(rule)), L.T("ColourDefault"));
            var colourLine = Ui.Labelled(L.T("LookColour"), colour, 12);
            presets.Children.Add(colourLine);

            var show = Ui.Button(L.T("LookShow"));
            show.Margin = new Thickness(0, 12, 0, 0);
            show.HorizontalAlignment = HorizontalAlignment.Left;
            show.Click += (_, _) => _demo(new[] { rule.Kind });
            presets.Children.Add(show);

            // Beside the preview, or under it on a narrow page: side by side the
            // presets were cut to their first word.
            var top = new WrapPanel { Orientation = Orientation.Horizontal };
            preview.Margin = new Thickness(0, 2, 24, Ui.Gap3);
            top.Children.Add(preview);
            top.Children.Add(presets);

            // The look as it plays and the three presets on the left; every fine
            // field on the right, open. They were folded under "More", and the
            // fold had to be opened again on every rule.
            var left = new StackPanel();
            left.Children.Add(top);
            // Where it shows and how strong the wash is go under the preview; the
            // word and the motion fill the right. All on the right left the
            // preview's column standing over empty space.
            var under = new StackPanel { Margin = new Thickness(0, Ui.Gap4, 0, 0) };
            left.Children.Add(under);
            var fine = new StackPanel();
            body.Children.Add(Ui.Pair(left, fine, stackBelow: 820));
            body = left;

            // A preview with its picture always on shows no tint and no word: nothing
            // is drawn over a client's picture. Said here, where the look is set,
            // with the one press that changes it - the setting itself lives with
            // the previews, under "Visibility" of all previews.
            if (_config.Preview.Picture == PreviewPicture.Always && !string.Equals(rule.Kind, nameof(EventKind.Disconnect), StringComparison.OrdinalIgnoreCase))
            {
                var off = Ui.Hint(L.T("LookPictureOn"), top: 12);
                off.Foreground = Ui.Ailing;
                body.Children.Add(off);

                var fix = Ui.SmallButton(L.T("LookPictureFix"));
                fix.Margin = new Thickness(0, 8, 0, 0);
                fix.HorizontalAlignment = HorizontalAlignment.Left;
                AutomationProperties.SetAutomationId(fix, "alert.picture-fix");
                fix.Click += (_, _) =>
                {
                    _config.Preview.Picture = PreviewPicture.HideOnEvent;
                    _save();
                    FillRule();
                };
                body.Children.Add(fix);
            }

            // Every change below replays the preview and says whether the look is
            // still one of the three.
            void Changed()
            {
                _save();
                Replay();
                syncing = true;
                var matched = LookPreset.Of(look);
                foreach (var (preset, choice) in choices) choice.IsChecked = ReferenceEquals(preset, matched);
                own.Visibility = matched is null ? Visibility.Visible : Visibility.Collapsed;
                syncing = false;
            }

            colour.Picked += c =>
            {
                look.Colour = c is { A: > 0 } chosen ? $"#{chosen.R:X2}{chosen.G:X2}{chosen.B:X2}" : "";
                colour.Show(ColourText.Parse(look.Colour));
                Changed();
            };

            // ---- the fine fields, as lines -------------------------------------
            void LineIn(Panel host, string title, string? line, UIElement control, UIElement? below = null)
            {
                if (control is FrameworkElement placed) placed.Margin = new Thickness(0);
                host.Children.Add(Ui.SettingLine(title, line, control, first: host.Children.Count == 0, below: below));
            }
            void Line(string title, string? line, UIElement control, UIElement? below = null) => LineIn(fine, title, line, control, below);

            CheckBox LookFlag(Panel host, string caption, bool value, Action<bool> set)
            {
                var box = Flag(host, caption, value, set);
                box.Checked   += (_, _) => Changed();
                box.Unchecked += (_, _) => Changed();
                return box;
            }

            // Where it shows. There is no "ring": the ring says which client is in front.
            var channels = Ui.Chips();
            LookFlag(channels, L.T("LookFill"), look.Fill, v => look.Fill = v);
            LookFlag(channels, L.T("LookOverlay"), look.Overlay, v => look.Overlay = v);
            LookFlag(channels, L.T("LookCaption"), look.Caption, v => look.Caption = v);
            LookFlag(channels, L.T("LookRow"), look.Row, v => look.Row = v);
            LineIn(under, L.T("LookWhere"), null, new Border(), channels);

            var strength = Ui.NumberBox(look.FillStrength, v => { look.FillStrength = (int)Math.Clamp(v, 5, 90); Changed(); }, "%");
            LineIn(under, Cap(L.T("LookFillStrength")), null, strength);

            var word = Ui.Field(look.OverlayText, 120);
            word.TextChanged += (_, _) => { look.OverlayText = word.Text.Trim(); Changed(); };
            Line(L.T("LookWordTitle"), null, word);

            // -- and how that word is drawn ---------------------------------------
            var size = Ui.NumberBox(look.WordScale,
                v => { look.WordScale = (int)Math.Clamp(v, 25, 300); Changed(); }, "%");
            Line(Cap(L.T("WordSize")), null, size);

            var where = new ComboBox { Width = 120, VerticalAlignment = VerticalAlignment.Center };
            var places = Enum.GetValues<AlertLook.WordPlace>();
            foreach (var place in places) where.Items.Add(L.T("WordAt" + place));
            where.SelectedIndex = Array.IndexOf(places, look.WordAt);
            where.SelectionChanged += (_, _) =>
            {
                if (where.SelectedIndex < 0) return;
                look.WordAt = places[where.SelectedIndex];
                Changed();
            };
            Line(L.T("WordPlaceTitle"), null, where);

            // Inheritable, and what it inherits is white rather than the rule's own
            // colour: the rule's colour is the wash behind the word.
            var wordColour = new ColourButton(inheritable: true, L.T("WordColourTitle"));
            wordColour.Show(ColourText.Parse(look.WordColour));
            wordColour.ShowInherited(Colors.White, L.T("WordColourDefault"));
            wordColour.Picked += picked =>
            {
                look.WordColour = picked is null ? "" : ColourText.Describe(picked.Value);
                wordColour.Show(picked);
                Changed();
            };
            Line(L.T("WordColourTitle"), null, wordColour);

            var mode = new ComboBox { Width = 120, VerticalAlignment = VerticalAlignment.Center };
            foreach (Blink m in Enum.GetValues<Blink>()) mode.Items.Add(L.T("Blink" + m));
            mode.SelectedIndex = (int)look.Blink;
            mode.SelectionChanged += (_, _) => { if (mode.SelectedIndex >= 0) { look.Blink = (Blink)mode.SelectedIndex; Changed(); } };
            Line(Cap(L.T("LookBlink")), null, mode);

            Line(Cap(L.T("LookPeriod")), null, Ui.NumberBox(look.PeriodMs,
                v => { look.PeriodMs = (int)Math.Clamp(v, AlertLook.MinPeriodMs, 5000); Changed(); }, L.T("LookMs")));

            var seconds = Ui.NumberBox(look.WhileItLasts ? 3 : look.DurationMs / 1000.0,
                v => { if (!look.WhileItLasts) { look.DurationMs = (int)Math.Round(Math.Max(0.5, v) * 1000); Changed(); } },
                L.T("AlertSeconds"));
            seconds.IsEnabled = !look.WhileItLasts;

            // Only the flows can last: damage coming in, repair coming in. A
            // decloak is a moment, and the switch would be a lie on it.
            UIElement? lastsRow = null;
            if (AlertLook.CanLast(rule.Kind))
            {
                var host = Ui.Chips();
                LookFlag(host, L.T("LookWhileLasts"), look.WhileItLasts,
                    v =>
                    {
                        // Off again, it lasts what the field beside it says - not
                        // a silent three seconds under a field showing five.
                        var field = seconds as TextBox ?? (seconds as Panel)?.Children.OfType<TextBox>().FirstOrDefault();
                        var shown = double.TryParse(field?.Text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out var s) && double.IsFinite(s) ? s : 3;
                        look.DurationMs = v ? 0 : (int)Math.Round(Math.Max(0.5, shown) * 1000);
                        seconds.IsEnabled = !v;
                    });
                lastsRow = host;
            }
            Line(Cap(L.T("LookDuration")), null, seconds, lastsRow);

            Replay();
            _ruleBlocks.Children.Add(Ui.Block(L.T("LookSection"), lookBody));
        }
    }

    /// <summary>The word the rule's event says: none for a flow, whose numbers already say it.</summary>
    private static string Label(AlertRule rule) => AlertEngine.IsFlow(rule.Kind) ? "" : AlertEngine.LabelFor(Sample(rule));

    /// <summary>
    /// "On the active client: show and sound / show only / nothing". The two
    /// flags underneath are as they were; this only names their combinations.
    /// The fourth - sound but nothing shown - is offered only to a rule that
    /// already has it, so nobody loses a setting they made.
    /// </summary>
    private ComboBox ActiveClientBox(AlertRule rule)
    {
        var options = new List<(string Caption, bool Silent, bool Hidden)>
        {
            (L.T("ActiveShowAndSound"), false, false),
            (L.T("ActiveShowOnly"), true, false),
            (L.T("ActiveNothing"), true, true),
        };
        if (!rule.OnlyWhenUnfocused && rule.ShowOnlyWhenUnfocused) options.Add((L.T("ActiveSoundOnly"), false, true));

        var box = new ComboBox { MinWidth = 190, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(box, "alert.active");
        foreach (var option in options) box.Items.Add(option.Caption);
        box.SelectedIndex = options.FindIndex(o => o.Silent == rule.OnlyWhenUnfocused && o.Hidden == rule.ShowOnlyWhenUnfocused);
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex < 0) return;
            var (_, silent, hidden) = options[box.SelectedIndex];
            rule.OnlyWhenUnfocused = silent;
            rule.ShowOnlyWhenUnfocused = hidden;
            _save();
            Paint();
        };

        return box;
    }

    /// <summary>An event of the rule's kind, only to ask what colour it would be.</summary>
    private static LogEvent Sample(AlertRule rule)
    {
        var pvp = string.Equals(rule.Kind, AlertEngine.DamageInPvp, StringComparison.OrdinalIgnoreCase);
        var scram = string.Equals(rule.Kind, AlertEngine.TackleScram, StringComparison.OrdinalIgnoreCase);

        return new LogEvent
        {
            Timestamp = DateTime.UtcNow, Character = "", Kind = AlertEngine.KindOf(rule.Kind), Text = "",
            FromPlayer = pvp, Module = scram ? "Scrambler" : null,
        };
    }

    /// <summary>The event kind in words, falling back to the raw name.</summary>
    private static string KindCaption(string kind)
    {
        var caption = L.T("Kind" + kind);
        return caption == "Kind" + kind ? kind : caption;
    }

    // ---- the scopes that are not rules ---------------------------------------------

    private readonly UIElement _pictureBlock;

    /// <summary>"Open Visibility": the player wants the previews page, where the picture setting lives.</summary>
    public event Action? PictureSettingsRequested;

    /// <summary>
    /// Whether a notification is seen on a preview depends on what the preview
    /// does with its picture. That setting lived here and under every preview's
    /// settings at once; it has one home now, with the previews, and this block
    /// says so and goes there.
    /// </summary>
    private UIElement BuildPictureBlock()
    {
        var body = Ui.Body();
        body.Children.Add(new TextBlock { Text = L.T("PictureMoved"), Foreground = Ui.Sub, FontSize = Ui.CaptionSize, TextWrapping = TextWrapping.Wrap });
        var open = Ui.Button(L.T("PictureOpenVisibility"));
        open.HorizontalAlignment = HorizontalAlignment.Left;
        open.Margin = new Thickness(0, Ui.Gap3, 0, 0);
        AutomationProperties.SetAutomationId(open, "alert.picture-open");
        open.Click += (_, _) => PictureSettingsRequested?.Invoke();
        body.Children.Add(open);
        return Ui.Block(L.T("PictureSection"), body);
    }

    private static string Cap(string text) => text.Length == 0 ? text : char.ToUpper(text[0]) + text[1..];

    private UIElement BuildWatchBlock()
    {
        var body = Ui.Body();

        // Notifications on or off, and their sound, are the head's two switches:
        // one place each, reached from any scope of the page.

        // The master. Every rule's own volume is a share of this one, so an
        // evening turned down keeps the balance between the rules.
        var master = Ui.NumberBox(_config.AlertVolume,
            v => { _config.AlertVolume = (int)Math.Clamp(v, 0, 100); _save(); }, "%");
        body.Children.Add(Ui.SettingLine(Cap(L.T("AlertVolumeAll")), (string?)null, master, first: true));

        return Ui.Block(L.T("WatchSection"), body);
    }

    /// <summary>
    /// The DPS meter: which of the three readings to show, where, and how they
    /// are drawn. Numbers, not alerts - they have no rule, no sound and no
    /// motion, just a place and a shape.
    /// </summary>
    private UIElement BuildMeterBlock()
    {
        var readings = _config.Readings;
        var body = Ui.Body();

        // A line for every reading: what it is, the tag the preview writes in its
        // colour under it, and where it shows as chips beside its colour. It was
        // a grid of bare tick boxes under three column heads, read cell by cell.
        var first = true;
        foreach (var kind in ReadingText.Order)
        {
            var show = readings.Row(kind);
            var tag = new TextBlock
            {
                Text = L.T(ReadingText.Label(kind), "").Trim(),
                FontWeight = FontWeights.SemiBold,
            };
            void PaintTag() => tag.Foreground = Ui.Frozen(ReadingText.Colour(kind));
            PaintTag();

            CheckBox Place(string key, bool value, Action<ReadingShow, bool> set)
            {
                var chip = Ui.Chip(L.T(key), value);
                chip.Margin = new Thickness(0, 0, Ui.Gap1, 0);
                chip.Checked   += (_, _) => { set(readings.Edit(kind), true);  _save(); };
                chip.Unchecked += (_, _) => { set(readings.Edit(kind), false); _save(); };
                return chip;
            }

            var colour = new ColourButton(inheritable: true, L.T("ReadingRow" + kind));
            colour.ShowInherited(IncomingColours.Of(kind), L.T("ColourDefault"));
            colour.Show(ColourText.Parse(show.Colour) is { A: > 0 } own ? own : null);
            colour.Picked += picked =>
            {
                // "None" is no colour for a number: it falls back to the default too.
                readings.Edit(kind).Colour = picked is { A: > 0 } c ? ColourText.Describe(c) : "";
                colour.Show(picked is { A: > 0 } ? picked : null);
                PaintTag();
                _save();
            };
            colour.Margin = new Thickness(Ui.Gap2, 0, 0, 0);

            // Wraps: under the words on a narrow page, the colour goes to a line of its own rather than off the edge.
            var places = new WrapPanel { Orientation = Orientation.Horizontal };
            places.Children.Add(Place("ReadingsOnTile", show.Tile, (r, v) => r.Tile = v));
            places.Children.Add(Place("ReadingsInCaption", show.Caption, (r, v) => r.Caption = v));
            places.Children.Add(Place("ReadingsOnCompact", show.Compact, (r, v) => r.Compact = v));
            places.Children.Add(colour);

            body.Children.Add(Ui.SettingLine(Cap(L.T("ReadingRow" + kind)), tag, places, first: first));
            first = false;
        }

        var tint = Ui.SettingSwitch(Cap(L.T("ReadingsTint")), readings.Tint);
        tint.Checked   += (_, _) => { readings.Tint = true;  _save(); };
        tint.Unchecked += (_, _) => { readings.Tint = false; _save(); };
        body.Children.Add(Ui.SettingLine(Cap(L.T("ReadingsTint")), (string?)null, tint));

        // The model: plain numbers, the balance scale, or two bars. The numbers
        // stay under every model; the shape goes beside them.
        var (models, modelChoices) = Ui.Segments("meter-model",
            (L.T("ReadingsModelNumbers"), readings.Model == MeterModel.Numbers),
            (L.T("ReadingsModelBalance"), readings.Model == MeterModel.Balance),
            (L.T("ReadingsModelBars"), readings.Model == MeterModel.Bars));
        var modelOf = new[] { MeterModel.Numbers, MeterModel.Balance, MeterModel.Bars };
        for (var i = 0; i < modelChoices.Count; i++)
        {
            var which = modelOf[i];
            modelChoices[i].Checked += (_, _) => { readings.Model = which; _save(); };
        }
        body.Children.Add(Ui.SettingLine(Cap(L.T("ReadingsModel")), (string?)null, models));

        // Reaction: how fast the meter chases the truth. The seconds behind it
        // are its line: how long a volley stays in the number is what it sets.
        var reaction = new ScaleSlider(1, 100) { Width = 220 };
        reaction.SetSilently(readings.Reaction);
        var memory = new TextBlock { Text = L.T("ReadingsReactionSeconds", readings.Reactivity.TotalSeconds) };
        reaction.ValueChanged += v =>
        {
            readings.Reaction = v;
            memory.Text = L.T("ReadingsReactionSeconds", readings.Reactivity.TotalSeconds);
            _save();
        };
        body.Children.Add(Ui.SettingLine(Cap(L.T("ReadingsReaction")), memory, reaction));

        // Full scale: what fills a bar, in the units the player already reads.
        var scale = Ui.NumberBox(readings.FullScale,
            v => { readings.FullScale = Math.Max(100, (int)Math.Round(v)); _save(); }, L.T("MeterPerSecond"), width: 64);
        body.Children.Add(Ui.SettingLine(Cap(L.T("ReadingsFullScale")), (string?)null, scale));

        return Ui.Block(L.T("ReadingsSection"), body);
    }

    /// <summary>
    /// A way to see the meter without a fight: made-up damage and repair fed
    /// to one pilot's meter by the same door a log line uses. Nothing is sent
    /// anywhere; it stops by itself after half a minute.
    /// </summary>
    private UIElement BuildMeterTryBlock()
    {
        if (_feeder is not { } feeder) return new Border();

        var body = Ui.Body();

        var who = new ComboBox { Width = 200 };

        void FillWho()
        {
            var names = _pilots();
            var kept = who.SelectedItem as string;
            who.ItemsSource = names;
            who.SelectedItem = kept is not null && names.Contains(kept) ? kept : names.FirstOrDefault();
        }

        who.DropDownOpened += (_, _) => FillWho();
        who.SelectionChanged += (_, _) => { if (who.SelectedItem is string name) feeder.Character = name; };
        FillWho();
        body.Children.Add(Ui.SettingLine(Cap(L.T("MeterTryPilot")), (string?)null, who, first: true));

        body.Children.Add(Ui.SettingLine(Cap(L.T("MeterTryDamage")), (string?)null,
            Ui.NumberBox(feeder.Dps, v => feeder.Dps = Math.Max(0, (int)v), L.T("MeterPerSecond"), width: 64)));
        body.Children.Add(Ui.SettingLine(Cap(L.T("MeterTryRepair")), (string?)null,
            Ui.NumberBox(feeder.Repair, v => feeder.Repair = Math.Max(0, (int)v), L.T("MeterPerSecond"), width: 64)));
        body.Children.Add(Ui.SettingLine(Cap(L.T("MeterTryNeut")), (string?)null,
            Ui.NumberBox(feeder.Neut, v => feeder.Neut = Math.Max(0, (int)v), L.T("MeterPerSecond"), width: 64)));
        body.Children.Add(Ui.SettingLine(Cap(L.T("MeterTryCap")), (string?)null,
            Ui.NumberBox(feeder.Cap, v => feeder.Cap = Math.Max(0, (int)v), L.T("MeterPerSecond"), width: 64)));

        var (shapes, shapeChoices) = Ui.Segments("meter-try-shape",
            (L.T("MeterTrySteady"), feeder.Mode == MeterFeeder.Shape.Steady),
            (L.T("MeterTryRamp"), feeder.Mode == MeterFeeder.Shape.Ramp),
            (L.T("MeterTryRandom"), feeder.Mode == MeterFeeder.Shape.Random));
        var shapeOf = new[] { MeterFeeder.Shape.Steady, MeterFeeder.Shape.Ramp, MeterFeeder.Shape.Random };
        for (var i = 0; i < shapeChoices.Count; i++)
        {
            var which = shapeOf[i];
            shapeChoices[i].Checked += (_, _) => feeder.Mode = which;
        }
        body.Children.Add(Ui.SettingLine(Cap(L.T("MeterTryShape")), (string?)null, shapes));

        var toggle = Ui.Primary(Ui.Button(L.T("MeterTryStart")));
        toggle.Margin = new Thickness(0, Ui.Gap3, 0, 0);
        toggle.HorizontalAlignment = HorizontalAlignment.Left;
        toggle.Click += (_, _) =>
        {
            if (feeder.Running) { feeder.Stop(); return; }

            FillWho();
            if (who.SelectedItem is string name) feeder.Character = name;
            feeder.Start();
        };
        feeder.RunningChanged += () => toggle.Content = L.T(feeder.Running ? "MeterTryStop" : "MeterTryStart");
        body.Children.Add(toggle);

        return Ui.Block(L.T("MeterTrySection"), body);
    }

    private UIElement BuildSystemBlock()
    {
        var s = _config.SystemLabel;
        var body = Ui.Body();

        var show = Ui.SettingSwitch(L.T("SystemShowTitle"), s.Show);
        show.Checked   += (_, _) => { s.Show = true;  _save(); };
        show.Unchecked += (_, _) => { s.Show = false; _save(); };
        body.Children.Add(Ui.SettingLine(L.T("SystemShowTitle"), (string?)null, show, first: true));

        CheckBox Place(string key, bool value, Action<bool> set)
        {
            var chip = Ui.Chip(L.T(key), value);
            chip.Checked   += (_, _) => { set(true);  _save(); };
            chip.Unchecked += (_, _) => { set(false); _save(); };
            return chip;
        }
        var where = Ui.Chips(
            Place("SystemOnTile", s.OnTile, v => s.OnTile = v),
            Place("SystemInCaption", s.InCaption, v => s.InCaption = v),
            Place("SystemOnCompact", s.OnCompact, v => s.OnCompact = v));
        body.Children.Add(Ui.SettingLine(L.T("LookWhere"), (string?)null, new Border(), below: where));

        var secs = Ui.NumberBox(s.Seconds, v => { s.Seconds = Math.Max(1, (int)v); _save(); }, L.T("SecondsShort"), 56);
        var secsLine = Ui.SettingLine(L.T("SystemSecondsTitle"), (string?)null, secs);
        secsLine.Visibility = s.When == SystemLabelWhen.AfterJump ? Visibility.Visible : Visibility.Collapsed;

        var (whens, whenChoices) = Ui.Segments("system-when",
            (L.T("SystemAlways"), s.When == SystemLabelWhen.Always),
            (L.T("SystemAfterJumpShort"), s.When == SystemLabelWhen.AfterJump));
        whenChoices[0].Checked += (_, _) => { s.When = SystemLabelWhen.Always; secsLine.Visibility = Visibility.Collapsed; _save(); };
        whenChoices[1].Checked += (_, _) => { s.When = SystemLabelWhen.AfterJump; secsLine.Visibility = Visibility.Visible; _save(); };
        body.Children.Add(Ui.SettingLine(Cap(L.T("SystemWhen")), (string?)null, whens));
        body.Children.Add(secsLine);

        var hide = Ui.SettingSwitch(L.T("SystemHideTitle"), s.HideOnAlert);
        hide.Checked   += (_, _) => { s.HideOnAlert = true;  _save(); };
        hide.Unchecked += (_, _) => { s.HideOnAlert = false; _save(); };
        body.Children.Add(Ui.SettingLine(L.T("SystemHideTitle"), (string?)null, hide));

        // The real system only appears after a real jump. This feeds a made-up
        // one to every live pilot, so the label can be seen and placed without
        // waiting at a gate - the fastest way to tell "nothing shows" apart from
        // "nothing has jumped yet".
        var preview = Ui.Button(L.T("SystemPreview"));
        preview.Margin = new Thickness(0, Ui.Gap3, 0, 0);
        preview.HorizontalAlignment = HorizontalAlignment.Left;
        preview.Click += (_, _) => _demo(new[] { "system" });
        body.Children.Add(preview);

        return Ui.Block(L.T("SystemSection"), body);
    }
}
