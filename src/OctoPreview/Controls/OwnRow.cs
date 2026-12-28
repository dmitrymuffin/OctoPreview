using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Shapes;

namespace OctoPreview.Controls;

/// <summary>
/// One row of a look that can be somebody's own or taken from above - a
/// pilot's from their account, a group or everybody; an account's or a
/// group's from everybody.
///
/// The control is always live and always shows what the preview has. Nothing
/// is switched on to change it: changing it is what makes it one's own. The
/// end of the row says the rest, and is one of three things:
///
///   * taken from above - quiet words naming from where;
///   * one's own - a bar at the row's start and a press back to where it came from;
///   * set by a group whose colours win - a lock, and a link to that group.
///     The control is shut: it cannot be changed here, and the row says where.
///
/// Four pages had four ways of saying "inherited" before this (28.12): grey
/// words in a field, a pair of segments, a caption on a button, nothing at all.
/// </summary>
public sealed class OwnRow
{
    private readonly FrameworkElement _control;
    private readonly ContentControl _end = new()
    {
        Focusable = false,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(Ui.Gap3, 0, 0, 0),
    };
    private readonly Rectangle _mark = new()
    {
        Width = 3, RadiusX = 1.5, RadiusY = 1.5,
        Fill = Ui.Accent,
        HorizontalAlignment = HorizontalAlignment.Left,
        Margin = new Thickness(-12, 7, 0, 7),
        Visibility = Visibility.Collapsed,
        IsHitTestVisible = false,
    };
    private readonly string _id;

    /// <summary>The row itself, for the block's column.</summary>
    public Grid Root { get; }

    /// <summary>The value is this pilot's, account's or group's own.</summary>
    public bool IsOwn { get; private set; }

    /// <summary>The value is set by a group and cannot be changed here.</summary>
    public bool IsLocked { get; private set; }

    public OwnRow(string caption, FrameworkElement control, string id)
    {
        _control = control;
        _id = id;
        control.VerticalAlignment = VerticalAlignment.Center;

        var line = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_end, Dock.Right);
        line.Children.Add(_end);
        line.Children.Add(control);

        // A panel round the line, so the row gives it the whole width.
        var holder = new Grid();
        holder.Children.Add(line);

        Root = Ui.LabelRow(caption, holder);
        Grid.SetRowSpan(_mark, 2);
        Root.Children.Add(_mark);
        AutomationProperties.SetAutomationId(Root, id);
    }

    /// <summary>Taken from above: quiet words naming from where.</summary>
    public void Inherits(string from)
    {
        Open();
        IsOwn = false;
        _mark.Visibility = Visibility.Collapsed;

        var words = Quiet(from);
        AutomationProperties.SetAutomationId(words, _id + ".from");
        _end.Content = words;
    }

    /// <summary>One's own: the bar, and a press that gives it back - named by where it goes back to.</summary>
    public void Own(string back, Action reset)
    {
        Open();
        IsOwn = true;
        _mark.Visibility = Visibility.Visible;

        var face = new StackPanel { Orientation = Orientation.Horizontal };
        face.Children.Add(Ui.Glyph("\uE7A7", 11, Ui.Accent));
        face.Children.Add(new TextBlock
        {
            Text = back,
            FontSize = Ui.CaptionSize,
            Foreground = Ui.Accent,
            Margin = new Thickness(Ui.Gap1 + 2, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });

        var press = Ui.Button("");
        press.Content = face;
        press.Padding = new Thickness(8, 3, 8, 3);
        AutomationProperties.SetAutomationId(press, _id + ".reset");
        AutomationProperties.SetName(press, back);
        press.Click += (_, _) => reset();
        _end.Content = press;
    }

    /// <summary>Set by a group whose colours win: the control is shut, and the link goes to that group.</summary>
    public void Locked(string words, string group, Action open)
    {
        IsOwn = false;
        IsLocked = true;
        _mark.Visibility = Visibility.Collapsed;
        _control.IsEnabled = false;
        _control.Opacity = 0.5;

        var text = Quiet(words + " ");
        text.Inlines.Add(Ui.Link(group, open, _id + ".group"));
        var lockMark = Ui.Glyph("\uE72E", 11, Ui.Faint);
        lockMark.Margin = new Thickness(0, 0, Ui.Gap1 + 2, 0);

        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(lockMark);
        line.Children.Add(text);
        AutomationProperties.SetAutomationId(line, _id + ".locked");
        _end.Content = line;
    }

    /// <summary>Nothing above to take it from and nothing of one's own to give back: the row ends with its control.</summary>
    public void Plain()
    {
        Open();
        IsOwn = false;
        _mark.Visibility = Visibility.Collapsed;
        _end.Content = null;
    }

    private void Open()
    {
        if (!IsLocked) return;
        IsLocked = false;
        _control.IsEnabled = true;
        _control.Opacity = 1;
    }

    private static TextBlock Quiet(string text)
    {
        var words = new TextBlock
        {
            FontSize = Ui.CaptionSize,
            Foreground = Ui.Faint,
            VerticalAlignment = VerticalAlignment.Center,
        };
        words.Inlines.Add(new Run(text));
        return words;
    }
}
