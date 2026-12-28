using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OctoPreview.Config;
using OctoPreview.Hotkeys;
using OctoPreview.Input;
using OctoPreview.Localization;
using OctoPreview.Preview;

namespace OctoPreview.Controls;

/// <summary>
/// Every preview at once: the keys, how a preview looks - the part a profile
/// keeps and the part that is the same everywhere - how a skipped pilot is
/// marked, when previews are out of the way, the gestures on them, the login screens, and the clients: where the
/// hotkeys work and whether the inactive ones are minimized. The foot hides
/// and shows the previews.
///
/// "Visibility" is the one home of what a preview does with its picture during
/// a notification; the notifications page sends the player here for it.
/// </summary>
public sealed partial class PreviewsPanel
{
    private string AllSignature() => "all|" + OwnSignature();

    private View AllView()
    {
        var head = Head(Ui.Tile("\uE8A9", Ui.Accent), L.T("AllPreviews"), Array.Empty<UIElement>(), id: "all.title");

        var blocks = new List<UIElement>
        {
            AllKeysBlock(),
            AllLookBlock(),
            OwnSettingsBlock(),
            SkipLookBlock(),
            VisibilityBlock(),
            GesturesBlock(),
            LoginBlock(),
            ClientsBlock(),
        };

        var toggle = FootButton("\uED1A", L.T(_previews.OverlaysVisible ? "HideFloating" : "ShowFloating"), "previews.toggle");
        toggle.Click += (_, _) => { _previews.ToggleOverlays(); RefreshInspector(); };
        _inPlace.Add(() =>
        {
            if (toggle.Content is StackPanel face && face.Children.OfType<TextBlock>().LastOrDefault() is { } words)
                words.Text = L.T(_previews.OverlaysVisible ? "HideFloating" : "ShowFloating");
        });
        var foot = Foot("", toggle);

        return new View(head, blocks, foot);
    }

    // ---- keys ---------------------------------------------------------------------------

    private UIElement AllKeysBlock()
    {
        var body = new StackPanel();
        body.Children.Add(GlobalKey("ToggleOverlays", L.T("KeyToggleOverlays")));
        if (_config.DeveloperMode) body.Children.Add(GlobalKey("ToggleCrops", L.T("KeyToggleCrops")));
        body.Children.Add(GlobalKey("NextClient", L.T("KeyNextClient")));
        body.Children.Add(GlobalKey("PreviousClient", L.T("KeyPreviousClient")));
        body.Children.Add(GlobalKey("ToggleLock", L.T("KeyToggleLock")));

        body.Children.Add(PauseKey());
        body.Children.Add(ScopeRow());
        return Ui.PaneBlock(L.T("PreviewKeysSection"), body, id: "block.keys");
    }

    /// <summary>
    /// The key that pauses the rest, for chat or a game that wants the same keys.
    /// A key like its neighbours: set, it works; empty, there is none. It had a
    /// switch beside the field (to 28.12), the only one in the block, and nothing
    /// said whether it meant "paused now" or "this key is on".
    /// </summary>
    private UIElement PauseKey()
    {
        var settings = _config.Preview;
        var box = new GestureBox { Gesture = Gesture.Parse(settings.PauseKeysEnabled ? settings.PauseKeysGesture : "") };
        box.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetAutomationId(box, "keys.pause");
        AutomationProperties.SetName(box, L.T("PauseKeysLower"));
        box.GestureChanged += gesture =>
        {
            if (_syncing) return;
            settings.PauseKeysEnabled = !gesture.IsEmpty;
            if (!gesture.IsEmpty) settings.PauseKeysGesture = gesture.ToString();
            Did("setting", gesture.IsEmpty ? "pause key cleared" : $"pause key {gesture}");
            _save();
            GesturesChanged?.Invoke();
        };
        return Ui.LabelRow(L.T("PauseKeysLower"), box);
    }

    /// <summary>Where the hotkeys work: everywhere, or only with EVE or a preview in front.</summary>
    private UIElement ScopeRow()
    {
        var scopes = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        var everywhere = Ui.Choice("hotkey-scope", L.T("ScopeGlobal"), !_config.HotkeysOnlyInEve);
        var inEve = Ui.Choice("hotkey-scope", L.T("ScopeEve"), _config.HotkeysOnlyInEve);
        AutomationProperties.SetAutomationId(everywhere, "scope.everywhere");
        AutomationProperties.SetAutomationId(inEve, "scope.eve");
        // Asked for, not done: claiming and releasing the keys goes through the hotkey manager.
        everywhere.Checked += (_, _) => { if (!_syncing) HotkeyScopeChanged?.Invoke(false); };
        inEve.Checked += (_, _) => { if (!_syncing) HotkeyScopeChanged?.Invoke(true); };
        scopes.Children.Add(everywhere);
        scopes.Children.Add(inEve);
        _inPlace.Add(() =>
        {
            everywhere.IsChecked = !_config.HotkeysOnlyInEve;
            inEve.IsChecked = _config.HotkeysOnlyInEve;
        });
        return Ui.LabelRow(L.T("HotkeyScopeLower"), scopes, top: true);
    }

    /// <summary>
    /// The key of one of the actions on every preview, made if the settings
    /// predate it. Nothing else writes these, so a missing one means an older
    /// file rather than a key cleared on purpose.
    /// </summary>
    private HotkeyBinding Binding(string action)
    {
        if (_config.Hotkeys.FirstOrDefault(b => b.Action == action) is { } found) return found;
        var binding = new HotkeyBinding { Action = action, Gesture = "" };
        _config.Hotkeys.Add(binding);
        return binding;
    }

    /// <summary>
    /// A key of one of the actions on every preview, with a note under it when a
    /// group uses the same key - two meanings on one key used to be found out only
    /// as "Tab cycles in the wrong order".
    /// </summary>
    private UIElement GlobalKey(string action, string caption)
    {
        var box = new GestureBox { Gesture = Gesture.Parse(Binding(action).Gesture) };
        AutomationProperties.SetAutomationId(box, "key." + action);
        AutomationProperties.SetName(box, caption);
        box.GestureChanged += gesture =>
        {
            if (_syncing) return;
            Binding(action).Gesture = gesture.IsEmpty ? "" : gesture.ToString();
            _save();
            HotkeysChanged?.Invoke();
        };

        var clash = new TextBlock
        {
            Foreground = Ui.Ailing,
            FontSize = Ui.CaptionSize,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, Ui.Gap1, 0, Ui.Gap1),
            Visibility = Visibility.Collapsed,
        };
        void ShowClash()
        {
            var clashes = HotkeyPlan.ClashesWith(_config, Binding(action).Gesture);
            if (clashes.Count == 0)
            {
                clash.Visibility = Visibility.Collapsed;
                return;
            }
            var names = string.Join(", ", clashes.Select(c => c.Role switch
            {
                HotkeyPlan.Role.Forward => L.T("ClashForward", L.Named(c.Group.Name)),
                HotkeyPlan.Role.Back => L.T("ClashBack", L.Named(c.Group.Name)),
                _ => L.T("ClashMember", L.Named(c.Group.Name), c.Member ?? ""),
            }));

            // The cycles yield to a group; the toggles are bound first and keep the key.
            var cycles = action is "NextClient" or "PreviousClient";
            clash.Text = L.T(cycles ? "ClashGroupWins" : "ClashGlobalWins", names);
            clash.Visibility = Visibility.Visible;
        }
        ShowClash();
        _inPlace.Add(ShowClash);

        // The warning under its own field, wherever the row puts the field.
        var field = new StackPanel();
        box.HorizontalAlignment = HorizontalAlignment.Left;
        field.Children.Add(box);
        field.Children.Add(clash);
        return Ui.LabelRow(caption, field);
    }

    // ---- look -----------------------------------------------------------------------------

    private UIElement AllLookBlock()
    {
        // The part a profile keeps: the size, how solid, the two colours.
        var mine = new StackPanel();

        var scale = new ScaleSlider(PreviewSettings.MinScale, PreviewSettings.MaxScale);
        scale.SetSilently(_config.Preview.Scale);
        scale.ValueChanged += value => { if (!_syncing) _previews.SetGlobalScale(value); };
        AutomationProperties.SetAutomationId(scale, "all.size");
        mine.Children.Add(Ui.LabelRow(L.T("SizeLower"), scale));

        var opacity = new ScaleSlider(0, 100);
        opacity.SetSilently(Math.Clamp((int)Math.Round(_config.Preview.Opacity * 100.0 / 255), 0, 100));
        opacity.ValueChanged += percent =>
        {
            if (_syncing) return;
            _previews.SetPreviewOpacity((byte)Math.Clamp((int)Math.Round(percent * 255.0 / 100), 0, 255));
        };
        mine.Children.Add(Ui.LabelRow(L.T("OpacityLower"), opacity));

        // The level everything else inherits from always has a colour of its own.
        var backdrop = new ColourButton(inheritable: false, L.T("Backdrop"));
        backdrop.Show(ColourText.Parse(_config.Preview.FrameColour));
        backdrop.Picked += colour => { if (!_syncing && colour is { } picked) _previews.SetGlobalFrameColour(picked); };
        mine.Children.Add(Ui.LabelRow(L.T("BackdropLower"), backdrop));

        var active = new ColourButton(inheritable: false, L.T("ActiveFrame"));
        active.Show(ColourText.Parse(_config.Preview.ActiveColour));
        active.Picked += colour => { if (!_syncing && colour is { } picked) _previews.SetGlobalActiveColour(picked); };
        mine.Children.Add(Ui.LabelRow(L.T("ActiveFrameLower"), active));

        // Windows 11 rounds the preview, picture and all; Windows 10 keeps it square.
        var corners = new CheckBox { IsChecked = _config.Preview.RoundCorners };
        AutomationProperties.SetAutomationId(corners, "all.round-corners");
        corners.Checked += (_, _) => { if (_syncing) return; _previews.SetRoundCorners(true); _save(); Did("look", "corners round"); };
        corners.Unchecked += (_, _) => { if (_syncing) return; _previews.SetRoundCorners(false); _save(); Did("look", "corners square"); };

        // The part that is the same in every profile: how the active frame moves.
        var frame = new StackPanel();
        var style = new ComboBox { Width = 180 };
        var styles = Enum.GetValues<ActiveFrameStyle>();
        foreach (var each in styles) style.Items.Add(L.T("ActiveStyle" + each));
        style.SelectedIndex = (int)_config.Preview.ActiveStyle;
        AutomationProperties.SetAutomationId(style, "all.frame-style");
        frame.Children.Add(Ui.LabelRow(L.T("FrameStyleLower"), style));

        var speed = new ScaleSlider(1, 100);
        speed.SetSilently(Math.Clamp(_config.Preview.ActiveSpeed, 1, 100));
        speed.ValueChanged += value => { if (!_syncing) _previews.SetActiveSpeed(value); };
        var speedRow = Ui.LabelRow(L.T("SpeedLower"), speed);
        speedRow.Visibility = _config.Preview.ActiveStyle == ActiveFrameStyle.Static ? Visibility.Collapsed : Visibility.Visible;
        frame.Children.Add(speedRow);
        style.SelectionChanged += (_, _) =>
        {
            if (_syncing || style.SelectedIndex < 0) return;
            var picked = styles[style.SelectedIndex];
            _previews.SetActiveStyle(picked);
            speedRow.Visibility = picked == ActiveFrameStyle.Static ? Visibility.Collapsed : Visibility.Visible;
        };

        var thickness = new ScaleSlider(1, 12);
        thickness.SetSilently(Math.Clamp(_config.Preview.ActiveThickness, 1, 12));
        thickness.ValueChanged += value => { if (!_syncing) _previews.SetActiveThickness(value); };
        frame.Children.Add(Ui.LabelRow(L.T("ThicknessLower"), thickness));

        // The mirror a compact list opens under the pointer, bigger than what is
        // kept on screen all evening: the list is there because the previews are not.
        var peek = new ScaleSlider(PreviewSettings.MinScale, PreviewSettings.MaxScale);
        peek.SetSilently(_config.Preview.PeekScale);
        peek.ValueChanged += value =>
        {
            if (_syncing) return;
            _config.Preview.PeekScale = value;
            _save();
        };
        AutomationProperties.SetAutomationId(peek, "all.peek");

        // The corners with the size and the colours: a heading of their own for one switch was a heading too many.
        mine.Children.Add(Ui.SwitchRow(L.T("RoundCorners"), corners));

        var body = new StackPanel();
        body.Children.Add(Ui.Part(L.T("LookSizeColours"), mine, first: true));
        body.Children.Add(Ui.Part(L.T("ActiveFrame"), frame));

        // The list's, not the frame's: it sat under "Active frame" and read as the frame's size.
        body.Children.Add(Ui.Part(L.T("CompactListPart"), Ui.LabelRow(L.T("PeekLower"), peek)));
        return Ui.PaneBlock(L.T("PreviewLookSection"), body, id: "block.look");
    }

    /// <summary>
    /// How a pilot out of the rotation is marked: three switches, any of them
    /// together, and how faint. One answer for every profile, group and list. A
    /// block of its own: as the last part of "Look" it was not found (17.12).
    /// </summary>
    private UIElement SkipLookBlock()
    {
        var part = new StackPanel();
        var settings = _config.Preview;

        CheckBox Switch(string title, string id, bool on, Action<bool> set)
        {
            var box = new CheckBox { IsChecked = on };
            AutomationProperties.SetAutomationId(box, id);
            void Changed(bool value) { if (_syncing) return; set(value); _previews.ApplySkipLook(); }
            box.Checked += (_, _) => Changed(true);
            box.Unchecked += (_, _) => Changed(false);
            part.Children.Add(Ui.SwitchRow(L.T(title), box));
            return box;
        }

        var left = new ScaleSlider(PreviewSettings.SkipOpacityMin, PreviewSettings.SkipOpacityMax);
        left.SetSilently(Math.Clamp(settings.SkipOpacity, PreviewSettings.SkipOpacityMin, PreviewSettings.SkipOpacityMax));
        AutomationProperties.SetAutomationId(left, "skip.opacity");
        left.ValueChanged += percent => { if (_syncing) return; settings.SkipOpacity = percent; _previews.ApplySkipLook(); };
        var leftRow = Ui.LabelRow(L.T("SkipOpacityLower"), left);
        leftRow.Visibility = settings.SkipFade ? Visibility.Visible : Visibility.Collapsed;

        Switch("SkipFadeTitle", "skip.fade", settings.SkipFade, on =>
        {
            settings.SkipFade = on;
            leftRow.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        });
        part.Children.Add(leftRow);
        Switch("SkipCrossTitle", "skip.cross", settings.SkipCross, on => settings.SkipCross = on);
        Switch("SkipStrikeTitle", "skip.strike", settings.SkipStrike, on => settings.SkipStrike = on);
        return Ui.PaneBlock(L.T("SkipLookTitle"), part, id: "block.skipped");
    }

    // ---- visibility -------------------------------------------------------------------------

    private UIElement VisibilityBlock()
    {
        var body = new StackPanel();

        CheckBox Flag(string id, bool on, Action<bool> set)
        {
            var box = new CheckBox { IsChecked = on };
            AutomationProperties.SetAutomationId(box, id);
            box.Checked += (_, _) => { if (_syncing) return; set(true); _save(); };
            box.Unchecked += (_, _) => { if (_syncing) return; set(false); _save(); };
            return box;
        }

        body.Children.Add(Ui.SwitchRow(L.T("HideActive"), Flag("all.hide-active", _config.Preview.HideActiveClientThumbnail, v => _config.Preview.HideActiveClientThumbnail = v)));
        body.Children.Add(Ui.SwitchRow(L.T("HideInactive"), Flag("all.hide-inactive", _config.Preview.HideWhenEveInactive, v => _config.Preview.HideWhenEveInactive = v)));

        // The picture and the notifications: never one over the other.
        var choices = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        var radios = new List<(PreviewPicture Mode, RadioButton Choice)>();
        var back = Ui.NumberBox(_config.Preview.PictureReturnSeconds, v =>
        {
            _config.Preview.PictureReturnSeconds = (int)Math.Clamp(Math.Round(v),
                PictureGate.ShortestReturn.TotalSeconds, PictureGate.LongestReturn.TotalSeconds);
            _save();
        }, L.T("SecondsShort"));
        foreach (var mode in Enum.GetValues<PreviewPicture>())
        {
            var choice = Ui.Choice("all-picture", L.T("Picture" + mode), _config.Preview.Picture == mode);
            AutomationProperties.SetAutomationId(choice, "picture." + mode);
            var captured = mode;
            choice.Checked += (_, _) =>
            {
                if (_syncing) return;
                _config.Preview.Picture = captured;
                back.IsEnabled = captured == PreviewPicture.HideOnEvent;
                _save();
            };
            radios.Add((mode, choice));
            choices.Children.Add(choice);
        }
        body.Children.Add(Ui.LabelRow(L.T("PictureMode"), choices, top: true));
        back.IsEnabled = _config.Preview.Picture == PreviewPicture.HideOnEvent;
        body.Children.Add(Ui.LabelRow(L.T("PictureReturn"), back));

        // The notifications page can flip the same setting from a rule.
        _inPlace.Add(() =>
        {
            foreach (var (mode, choice) in radios) choice.IsChecked = _config.Preview.Picture == mode;
            back.IsEnabled = _config.Preview.Picture == PreviewPicture.HideOnEvent;
        });

        if (_config.DeveloperMode)
        {
            body.Children.Add(Ui.SwitchRow(L.T("HideCropsActive"), Flag("all.hide-crops-active", _config.Preview.HideCropsOfActiveClient, v => _config.Preview.HideCropsOfActiveClient = v)));
            body.Children.Add(Ui.SwitchRow(L.T("HideCropsInactive"), Flag("all.hide-crops-inactive", _config.Preview.HideCropsWhenEveInactive, v => _config.Preview.HideCropsWhenEveInactive = v)));
        }

        return Ui.PaneBlock(L.T("PreviewVisibilitySection"), body, id: "block.visibility");
    }

    // ---- gestures ----------------------------------------------------------------------------

    private UIElement GesturesBlock()
    {
        var body = new StackPanel();
        var settings = _config.Preview;
        body.Children.Add(GestureLine(L.T("SkipGestureTitle"), "gesture.skip", settings.SkipGestureEnabled, settings.SkipGesture,
            on => settings.SkipGestureEnabled = on, text => settings.SkipGesture = text));
        body.Children.Add(GestureLine(L.T("HotGestureTitle"), "gesture.hot", settings.HotGestureEnabled, settings.HotGesture,
            on => settings.HotGestureEnabled = on, text => settings.HotGesture = text));
        return Ui.PaneBlock(L.T("GestureBlock"), body, id: "block.gestures");
    }

    /// <summary>A gesture on a preview: what it does, its key, and a switch that turns it off without forgetting the key.</summary>
    private UIElement GestureLine(string title, string id, bool enabled, string gesture, Action<bool> setEnabled, Action<string> setGesture)
    {
        var on = new CheckBox { IsChecked = enabled };
        AutomationProperties.SetAutomationId(on, id);
        on.Checked += (_, _) => { setEnabled(true); _save(); GesturesChanged?.Invoke(); };
        on.Unchecked += (_, _) => { setEnabled(false); _save(); GesturesChanged?.Invoke(); };

        var box = Ui.SmallKey(Gesture.Parse(gesture), g => { setGesture(g.IsEmpty ? "" : g.ToString()); _save(); GesturesChanged?.Invoke(); }, id + ".key");
        box.MinWidth = 96;
        AutomationProperties.SetName(box, title);

        var row = Ui.SwitchRow(title, on);
        row.ColumnDefinitions.Insert(1, new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(on, 2);
        box.Margin = new Thickness(Ui.Gap3, 0, 0, 0);
        Grid.SetColumn(box, 1);
        row.Children.Add(box);
        return row;
    }

    // ---- the clients ----------------------------------------------------------------------------

    /// <summary>Whether the clients behind are minimized: about every client, so with every preview. Where the keys work went to the keys (28.12).</summary>
    private UIElement ClientsBlock()
    {
        var body = new StackPanel();

        var minimise = new CheckBox { IsChecked = _config.MinimizeInactive };
        AutomationProperties.SetAutomationId(minimise, "all.minimize");
        minimise.Checked += (_, _) => { if (!_syncing) SetMinimize(true); };
        minimise.Unchecked += (_, _) => { if (!_syncing) SetMinimize(false); };
        body.Children.Add(Ui.SwitchRow(L.T("MinimizeInactive"), minimise));

        _inPlace.Add(() => minimise.IsChecked = _config.MinimizeInactive);

        return Ui.PaneBlock(L.T("ClientsBlock"), body, id: "block.clients");
    }
}
