using System.Windows;
using System.Windows.Controls;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// The one question before closing every client: are you sure. A plain MessageBox
/// cannot carry the "don't show again" tick the player asked for, so this is the
/// small themed dialog that can. Short on purpose - the tick is what turns it off,
/// not a wall of text nobody reads twice.
/// </summary>
public static class CloseConfirm
{
    /// <summary>
    /// Asks, and reports whether to go ahead. When it returns true, <paramref
    /// name="dontAskAgain"/> says the box was ticked, so the caller can stop asking.
    /// </summary>
    public static bool Ask(Window owner, out bool dontAskAgain)
    {
        var confirmed = false;

        var body = Ui.Text(L.T("CloseClientsBody"));
        body.Margin = new Thickness(0, 12, 0, 0);

        var dontShow = Ui.Check(L.T("DontShowAgain"), false);
        dontShow.Margin = new Thickness(0, 16, 0, 0);

        var cancel = Ui.Button(L.T("Cancel"));
        var close = Ui.Button(L.T("CloseClientsConfirm"));
        close.Margin = new Thickness(8, 0, 0, 0);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 24, 0, 0),
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(close);

        var stack = new StackPanel { Margin = new Thickness(24) };
        stack.Children.Add(Ui.Heading(L.T("CloseClientsTitle")));
        stack.Children.Add(body);
        stack.Children.Add(dontShow);
        stack.Children.Add(buttons);

        var dialog = new Window
        {
            Title = L.T("CloseClientsTitle"),
            Owner = owner,
            Content = stack,
            Background = Ui.Window,
            Width = 400,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Icon = OctoPreview.Branding.WindowIcon(),
        };

        cancel.Click += (_, _) => { confirmed = false; dialog.Close(); };
        close.Click += (_, _) => { confirmed = true; dialog.Close(); };

        dialog.ShowDialog();

        // Only when they actually chose to close: ticking the box and then
        // cancelling is not a standing "never ask me before closing everything".
        dontAskAgain = confirmed && dontShow.IsChecked == true;
        return confirmed;
    }
}
