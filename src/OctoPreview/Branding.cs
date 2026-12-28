using System;
using System.Drawing;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Linq;
using System.Reflection;
using Microsoft.Win32;

namespace OctoPreview;

/// <summary>
/// The mark, in the inking that suits whatever it is sitting on.
///
/// The drawing is the same either way; only its outline changes. On a dark
/// taskbar the cream outline is what separates the navy body from the bar, and on
/// a light one that same cream outline glows and eats the shape - so it goes dark
/// instead. Measured on both grounds before it was built: with the wrong pairing
/// the icon is either a smudge or a halo.
///
/// The executable's own icon cannot take part. It is baked into the file and
/// Explorer reads it straight from there, so it ships in the on-dark inking and
/// stays that way. Everything drawn at runtime - the tray, the window, and the
/// taskbar button that follows the window - does follow the theme.
/// </summary>
public static class Branding
{
    /// <summary>The character ISK donations are pointed at.</summary>
    /// <remarks>
    /// A constant, not a setting. It was a config field once, which meant the name
    /// was written into every player's config.json and then read back from there -
    /// so changing it in the source changed nothing for anyone who had already run
    /// the app. It belongs to the author, like the mark above it.
    /// </remarks>
    public const string DonationCharacter = "nebo uronit";

    /// <summary>
    /// The public repository: where updates are looked for (its GitHub
    /// Releases, and nothing else - see Updates/), and the address every
    /// request the tool makes names itself by. One constant, so moving the
    /// repository is one line.
    /// </summary>
    public const string RepoUrl = "https://github.com/dmitrymuffin/OctoPreview";

    /// <summary>The User-Agent of every request the tool makes: the build and where it comes from - nothing about the player.</summary>
    public static string UserAgent => $"OctoPreview/{Build} (+{RepoUrl})";

    /// <summary>
    /// What this build calls itself: "0.1.0-alpha.1 build 12". Read from the
    /// assembly rather than written twice, so it cannot go stale. The build
    /// number comes from BUILD at the repository root, via the project file.
    /// Still cut at '+' in case a build somewhere staples a commit hash on.
    /// </summary>
    /// <summary>The build number alone - "83" - or empty for a build that has none.</summary>
    public static string Build
    {
        get
        {
            var at = Version.LastIndexOf("build ", StringComparison.Ordinal);
            return at < 0 ? "" : Version[(at + 6)..].Trim();
        }
    }

    /// <summary>The public version alone - "1.0.0-beta": what <see cref="Version"/> says before the build.</summary>
    public static string Release
    {
        get
        {
            var at = Version.LastIndexOf(" build ", StringComparison.Ordinal);
            return at < 0 ? Version : Version[..at].Trim();
        }
    }

    /// <summary>
    /// This copy was made for a public release (build.ps1 -Installer: the
    /// installer and the zip that go up with it), not handed to a tester from
    /// the working repository.
    ///
    /// It decides one thing - what the copy is called. A release goes by its
    /// version, "1.0.0-beta", and updates from one version to the next; a
    /// working build is "1.0.0-beta build 167". Nothing else hangs on it: both
    /// are the same program with the same features.
    /// </summary>
    public static bool IsRelease { get; } = typeof(Branding).Assembly
        .GetCustomAttributes<System.Reflection.AssemblyMetadataAttribute>()
        .Any(m => m.Key == "PublicRelease" && string.Equals(m.Value, "true", StringComparison.OrdinalIgnoreCase));

    /// <summary>What the player sees this copy called: the version for a release, the version and the build otherwise.</summary>
    public static string Shown => IsRelease ? Release : Version;

    public static string Version
    {
        get
        {
            // This assembly, not the entry one: under a test host the entry
            // assembly is the runner, and the report then claims the tool is
            // whatever version xunit happens to be.
            var stamped = typeof(Branding).Assembly
                .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "";

            var plus = stamped.IndexOf('+');
            return plus < 0 ? stamped : stamped[..plus];
        }
    }

    private const string Personalize =
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    /// <summary>Raised when Windows switches between light and dark.</summary>
    public static event Action? Changed;

    private static bool _wired;

    /// <summary>
    /// True when the taskbar and tray are light. SystemUsesLightTheme is the one
    /// that describes the shell; AppsUseLightTheme describes application windows
    /// and can differ, which is exactly the mistake to avoid here - the icon sits
    /// on the shell.
    /// </summary>
    public static bool LightShell
    {
        get
        {
            try
            {
                return Registry.GetValue(Personalize, "SystemUsesLightTheme", 0) is int v && v != 0;
            }
            catch (Exception caught)
            {
                Diagnostics.ExceptionWatch.Caught(caught);
                return false;
            }
        }
    }

    private static string Pack => LightShell
        ? "pack://application:,,,/Assets/octopreview-on-light.ico"
        : "pack://application:,,,/Assets/octopreview-on-dark.ico";

    /// <summary>Starts watching for theme changes. Safe to call more than once.</summary>
    public static void Watch()
    {
        if (_wired) return;
        _wired = true;

        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            // General is what a light/dark switch reports. Anything narrower misses
            // it on some builds, and anything wider fires on wallpaper changes.
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color)
                Changed?.Invoke();
        };
    }

    /// <summary>The window and taskbar icon, in the current inking.</summary>
    /// <remarks>
    /// The frame is picked by hand. Handed a multi-frame .ico, BitmapImage decodes
    /// the 16-pixel one and nothing else, so the shell gets a 16-pixel image to draw
    /// on a 32-pixel taskbar button - measured against the neighbouring buttons, it
    /// came out half their size. Take a frame with room to spare and let Windows
    /// scale it down for the title bar instead, which it does well; scaling up is
    /// what it does badly.
    /// </remarks>
    /// <summary>
    /// The mark at its largest, for showing inside the window (the first start).
    /// The one drawn for a dark ground, whatever the shell's theme: the window
    /// is dark. Null when it cannot be read - the page goes without a picture.
    /// </summary>
    public static ImageSource? Mark()
    {
        try
        {
            // Named with its assembly, so it is found from any host of this code.
            var stream = System.Windows.Application.GetResourceStream(
                new Uri("/OctoPreview;component/Assets/octopreview-on-dark.ico", UriKind.Relative))?.Stream;
            if (stream is null) return null;

            var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            BitmapFrame? best = null;
            foreach (var frame in decoder.Frames)
                if (best is null || frame.PixelWidth > best.PixelWidth) best = frame;
            return best;
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            return null;
        }
    }

    public static ImageSource? WindowIcon()
    {
        try
        {
            var stream = System.Windows.Application.GetResourceStream(new Uri(Pack))?.Stream;
            if (stream is null) return null;

            var decoder = new IconBitmapDecoder(
                stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);

            BitmapFrame? best = null;
            foreach (var frame in decoder.Frames)
            {
                // The smallest frame that still covers a taskbar button at 150%.
                if (frame.PixelWidth < 64) continue;
                if (best is null || frame.PixelWidth < best.PixelWidth) best = frame;
            }

            return best ?? decoder.Frames[decoder.Frames.Count - 1];
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            return null;
        }
    }

    /// <summary>
    /// The tray icon, at the size the notification area asked for. Reading the .ico
    /// rather than the executable matters: ExtractAssociatedIcon hands back one
    /// 32-pixel frame, and a squashed octopus is a smudge.
    /// </summary>
    public static Icon? TrayIcon()
    {
        try
        {
            var stream = System.Windows.Application.GetResourceStream(new Uri(Pack))?.Stream;
            if (stream is null) return null;

            var wanted = System.Windows.Forms.SystemInformation.SmallIconSize;
            return new Icon(stream, wanted.Width, wanted.Height);
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            return null;
        }
    }
}
