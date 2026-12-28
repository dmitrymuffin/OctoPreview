using System.Windows;
using System.Windows.Controls;
using OctoPreview.Diagnostics;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// The question a safe start asks: normally, once without overlays, or with the
/// settings put aside. Three buttons that say what they do, rather than a
/// message box whose Yes, No and Cancel the text has to translate.
/// </summary>
public sealed class SafeStartWindow : Window
{
    public SafeStart.Choice Choice { get; private set; } = SafeStart.Choice.Normal;

    public SafeStartWindow(string settingsPath)
    {
        Title = L.T("SafeStartTitle");
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Ui.PageFill;
        Icon = Branding.WindowIcon();
        Topmost = true;

        var body = new StackPanel { Margin = new Thickness(24, 16, 24, 16) };
        body.Children.Add(Ui.Heading(L.T("SafeStartHeading")));
        body.Children.Add(Ui.Hint(L.T("SafeStartBody", settingsPath), top: 8));

        body.Children.Add(Option(L.T("SafeStartNormal"), L.T("SafeStartNormalHelp"), SafeStart.Choice.Normal, top: 16));
        body.Children.Add(Option(L.T("SafeStartNoOverlays"), L.T("SafeStartNoOverlaysHelp"), SafeStart.Choice.NoOverlays, top: 10));
        body.Children.Add(Option(L.T("SafeStartFresh"), L.T("SafeStartFreshHelp"), SafeStart.Choice.Fresh, top: 10));

        var page = new Border { Child = body };
        page.Resources.Add(typeof(Button), Ui.ButtonStyle());
        Content = page;

        SourceInitialized += (_, _) =>
            Interop.Dwm.UseDarkTitleBar(new System.Windows.Interop.WindowInteropHelper(this).Handle);
    }

    private UIElement Option(string text, string help, SafeStart.Choice choice, double top)
    {
        var block = new StackPanel { Margin = new Thickness(0, top, 0, 0) };

        var button = Ui.Button(text);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Padding = new Thickness(12, 8, 12, 8);
        button.Click += (_, _) =>
        {
            Choice = choice;
            DialogResult = true;
        };
        block.Children.Add(button);
        block.Children.Add(Ui.Hint(help, top: 3));
        return block;
    }
}
