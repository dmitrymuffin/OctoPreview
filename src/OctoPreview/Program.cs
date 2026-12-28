using System;

namespace OctoPreview;

/// <summary>
/// Where the process starts. WPF would write this itself from App.xaml; it is
/// written by hand for the one thing that has to come before the application
/// exists: the installer's part (Velopack). An install, an update or an
/// uninstall runs the program with an argument of its own, and that run must
/// be answered and ended before anything else - before the single-instance
/// claim, the settings and the tray. See Updates/InstalledUpdates.RunHooks.
///
/// Everything else - the claim, the logs, the window - is App.OnStartup, as it
/// was.
/// </summary>
internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        Updates.InstalledUpdates.RunHooks(args);

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
