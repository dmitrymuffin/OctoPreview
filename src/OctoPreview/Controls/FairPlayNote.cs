using System.Windows;
using System.Windows.Controls;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// The note the tool shows once, the first time it runs: what it is, and the one
/// thing it asks in return - not to be run beside an input broadcaster.
///
/// It is not a wall and not a contract. OctoPreview cannot stop a broadcaster and
/// does not try; a fork could tear this out in a minute. It states an intent - one
/// press, one client, metadata only - so a player who reaches for ISBoxer next to
/// it has been told plainly that the pair is a ban risk, and so the tool's own
/// stance is on the record. Shown once, dismissed with one button, and never
/// again: the flag that gates it is written the moment it closes.
/// </summary>
public static class FairPlayNote
{
    public static void Show(Window owner)
    {
        var body = Ui.Text(L.T("FairPlayBody"));
        body.Margin = new Thickness(0, 12, 0, 0);

        var accept = Ui.Button(L.T("FairPlayAccept"));
        accept.HorizontalAlignment = HorizontalAlignment.Right;
        accept.Margin = new Thickness(0, 24, 0, 0);

        var stack = new StackPanel { Margin = new Thickness(24) };
        stack.Children.Add(Ui.Heading(L.T("FairPlayTitle")));
        stack.Children.Add(body);
        stack.Children.Add(accept);

        var dialog = new Window
        {
            Title = L.T("FairPlayTitle"),
            Owner = owner,
            Content = stack,
            Background = Ui.Window,
            Width = 480,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Icon = OctoPreview.Branding.WindowIcon(),
        };

        accept.Click += (_, _) => dialog.Close();
        dialog.ShowDialog();
    }
}
