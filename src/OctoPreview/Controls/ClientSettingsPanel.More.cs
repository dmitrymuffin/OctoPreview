using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OctoPreview.ClientSettings;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// "More": what is wanted once in a while and was in the way the rest of the
/// time - another settings profile to take from or carry into, a file from
/// somebody else, the reference saved to a file, one whole profile over another.
/// </summary>
public sealed partial class ClientSettingsPanel
{
    /// <summary>Opens "More". Internal so a test can reach the profiles without a click.</summary>
    internal void ShowMore()
    {
        _more.Visibility = Visibility.Visible;
        Rebuild();
    }

    private void FillMore()
    {
        if (_more.Visibility != Visibility.Visible || !_ready)
        {
            _more.Child = null;
            return;
        }

        var body = new StackPanel();
        body.Children.Add(StepHead(L.T("ClientSettingsMoreTitle")));

        // --- from where, to where ----------------------------------------------------
        if (_real.Count == 0)
        {
            body.Children.Add(Ui.Text(L.T("ClientSettingsNone", _root)));
        }
        else
        {
            var row = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var sources = _real.Concat(_packs).ToList();

            var from = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetAutomationId(from, "cs.from");
            foreach (var profile in sources) from.Items.Add(ProfileLabel(profile));
            from.SelectedIndex = _source is null ? -1 : sources.IndexOf(_source);
            from.SelectionChanged += (_, _) =>
            {
                if (from.SelectedIndex < 0 || from.SelectedIndex >= sources.Count) return;
                _setId = null;                  // a set has its own profile; another one is everybody's page
                _source = sources[from.SelectedIndex];
                if (!IsPack(_source)) Memory.LastProfile = _source.Key;
                _save();

                _reference = null;
                Say("", bad: false);
                KeepChoicesThatStillExist();
                Rebuild();
            };
            var left = Ui.Labelled(L.T("ClientSettingsFrom"), from);
            row.Children.Add(left);

            var to = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetAutomationId(to, "cs.to");
            foreach (var profile in _real) to.Items.Add(ProfileLabel(profile));
            to.SelectedIndex = _target is null ? -1 : _real.ToList().IndexOf(_target);
            to.SelectionChanged += (_, _) =>
            {
                if (to.SelectedIndex < 0 || to.SelectedIndex >= _real.Count) return;
                _setId = null;
                _target = _real[to.SelectedIndex];
                Memory.LastTarget = _target.Key;
                _save();

                _pilots.Clear();
                Say("", bad: false);
                KeepChoicesThatStillExist();
                Rebuild();
            };
            var right = Ui.Labelled(L.T("ClientSettingsTo"), to);
            Grid.SetColumn(right, 2);
            row.Children.Add(right);

            body.Children.Add(row);
            }

        // --- files ---------------------------------------------------------------------
        var tools = Ui.Row(top: 12);

        var import = Ui.SmallButton(L.T("ClientSettingsImport"));
        import.Margin = new Thickness(0, 0, 8, 0);
        import.Click += (_, _) => Import();
        tools.Children.Add(import);

        if (IsPack(_source))
        {
            var forget = Ui.SmallButton(L.T("ClientSettingsForget"));
            forget.Margin = new Thickness(0, 0, 8, 0);
            forget.Click += (_, _) =>
            {
                SettingsPack.Remove(_source!, _packsFolder);
                _source = null;
                Reload();
            };
            tools.Children.Add(forget);
        }

        if (ReferenceCharacter() is { } reference)
        {
            var export = Ui.SmallButton(L.T("ClientSettingsExport"));
            export.Margin = new Thickness(0, 0, 8, 0);
            export.Click += (_, _) => Export(reference, ReferenceAccount());
            tools.Children.Add(export);
        }

        body.Children.Add(tools);

        // --- one whole profile over another ----------------------------------------------
        if (_source is not null && _target is not null && !SameProfile && !IsPack(_source))
        {
            var steps = SettingsTransfer.PlanProfile(_source, _target);
            var source = _source;
            var target = _target;

            body.Children.Add(Ui.Hint(L.T("ClientSettingsWholeHelp", ProfileName(source), ProfileName(target), steps.Count), top: 12));

            var copy = Ui.SmallButton(L.T("ClientSettingsWholeApply"));
            copy.Margin = new Thickness(0, 8, 0, 0);
            copy.HorizontalAlignment = HorizontalAlignment.Left;
            copy.IsEnabled = steps.Count > 0 && _running == 0;
            copy.Click += (_, _) =>
            {
                var answer = MessageBox.Show(
                    L.T("ClientSettingsWholeConfirm", ProfileName(source), ProfileName(target), steps.Count),
                    L.T("ClientSettingsConfirmTitle"),
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (answer == MessageBoxResult.Yes)
                    Run(steps, L.T("ClientSettingsNoteWhole", ProfileName(source), ProfileName(target)), steps);
            };
            body.Children.Add(copy);
        }

        _more.Child = Card(body, right: 0);
    }

    private string ProfileLabel(SettingsProfile profile) => IsPack(profile)
        ? L.T("ClientSettingsPackItem", profile.Installation, profile.Characters.Count)
        : L.T("ClientSettingsProfileItem", profile.Installation, profile.Name, profile.Characters.Count);

    private static string ProfileName(SettingsProfile profile) => profile.Installation + " / " + profile.Name;
}
