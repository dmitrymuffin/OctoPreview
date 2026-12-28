using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace OctoPreview.Updates;

/// <summary>
/// A copy the installer put in (Velopack: %LOCALAPPDATA%\OctoPreview, the
/// program in current\ and Update.exe beside it): it can download a newer
/// release from GitHub Releases and restart into it.
///
/// The settings are not in that folder - they are in %APPDATA%\OctoPreview,
/// which neither an update nor an uninstall touches.
///
/// Velopack asks GitHub's API for the list of releases and downloads each
/// one's releases.win.json and, on the player's click, the package - every
/// address through <see cref="GitHubOnly"/>, which refuses anything that is
/// not github.com and sends the tool's own User-Agent. No login, no token,
/// nothing about the player: Velopack's GitHub source sends no id of the
/// install (its staged-rollout id is only read on this machine).
///
/// A copy run from a zip never builds one of these, and never starts Velopack
/// at all (<see cref="LooksInstalled"/>): it would only write a log of its own
/// into %LOCALAPPDATA%\velopack to say there is nothing installed.
/// </summary>
public sealed class InstalledUpdates : IReleaseFeed
{
    /// <summary>Given to the copy started after an update, so it opens its window whatever "start in the tray" says: the player asked for it from that window.</summary>
    public const string AfterUpdateArg = "--after-update";

    private readonly UpdateManager _manager;

    private InstalledUpdates(UpdateManager manager) => _manager = manager;

    public bool CanInstall => true;

    /// <summary>
    /// The installer's part of the start: an install, an update or an uninstall
    /// runs the program with an argument of its own, and Velopack answers it and
    /// ends the process here, before anything is built - so the single-instance
    /// claim, the tray and the settings are never reached. An ordinary start of an
    /// installed copy goes on; Velopack only puts in an update downloaded earlier
    /// and not yet in place (the player asked for it, and closed the program
    /// before it was done) - at the start, never in the middle of a session.
    /// </summary>
    public static void RunHooks(string[] args)
    {
        var hook = args.Length > 0 && (args[0].StartsWith("--veloapp-", StringComparison.OrdinalIgnoreCase) ||
                                       args[0].StartsWith("--squirrel-", StringComparison.OrdinalIgnoreCase));
        if (!hook && !LooksInstalled(Environment.ProcessPath)) return;

        try
        {
            VelopackApp.Build()
                .SetArgs(args)
                .SetLogger(new ToDevLog())
                // "Start with Windows" points at the copy being taken out, and
                // what the program wrote for itself goes with it - see Uninstall.
                .OnBeforeUninstallFastCallback(_ => Uninstall.Run())
                .Run();
        }
        catch (Exception ex)
        {
            // Whatever went wrong with the installer's part, the program itself
            // still starts: it is the update that is lost, not the session.
            Diagnostics.Problems.UpdateStartStep.Report(string.Join(" ", args), ex);
        }
    }

    /// <summary>
    /// True when the program sits where the installer puts it: sq.version beside
    /// it and Update.exe one folder up. Velopack's own test, made without
    /// Velopack, so a zip copy does not start it.
    /// </summary>
    internal static bool LooksInstalled(string? exe)
    {
        try
        {
            if (string.IsNullOrEmpty(exe) || Path.GetDirectoryName(exe) is not { } folder) return false;
            return File.Exists(Path.Combine(folder, "sq.version")) &&
                   File.Exists(Path.Combine(folder, "..", "Update.exe"));
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            return false;
        }
    }

    /// <summary>The feed for an installed copy, or null when this copy was not installed.</summary>
    public static InstalledUpdates? TryCreate(string repo, bool prerelease)
    {
        if (!LooksInstalled(Environment.ProcessPath)) return null;
        try
        {
            var manager = new UpdateManager(new GithubSource(repo, accessToken: null, prerelease, new GitHubOnly()));
            if (!manager.IsInstalled) return null;
            Diagnostics.DevLog.Note("update", $"installed copy {manager.CurrentVersion}, app id {manager.AppId}");
            if (manager.CurrentVersion is { } version) AppsEntry.Keep(Environment.ProcessPath, version.ToString());
            return new InstalledUpdates(manager);
        }
        catch (Exception ex)
        {
            Diagnostics.Problems.UpdateStartStep.Report("the update manager could not be made", ex);
            return null;
        }
    }

    public async Task<Found?> Newer(ReleaseVersion current, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var info = await _manager.CheckForUpdatesAsync().ConfigureAwait(false);
        cancel.ThrowIfCancellationRequested();
        if (info is null) return null;

        var version = ReleaseVersion.Parse(info.TargetFullRelease.Version.ToFullString());
        if (version is null) throw new FormatException($"the release's version does not read: {info.TargetFullRelease.Version}");
        return new Found(version, Branding.RepoUrl + "/releases", info);
    }

    public Task Download(Found found, Action<int> progress, CancellationToken cancel) =>
        _manager.DownloadUpdatesAsync(Info(found), progress, cancel);

    public void ApplyOnExit(Found found, bool restart) =>
        _manager.WaitExitThenApplyUpdates(Info(found).TargetFullRelease, silent: false, restart, restart ? new[] { AfterUpdateArg } : null);

    private static UpdateInfo Info(Found found) =>
        found.Payload as UpdateInfo ?? throw new InvalidOperationException("the release was not found by this feed");

    /// <summary>
    /// Velopack's downloader, held to GitHub: an address that is not github.com
    /// or api.github.com is refused before anything is sent. (GitHub itself
    /// sends a package on from github.com to its own file host; that redirect
    /// is GitHub's.) Every address is written to the dev log.
    /// </summary>
    internal sealed class GitHubOnly : HttpClientFileDownloader
    {
        internal static bool Allowed(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
            uri.Scheme == Uri.UriSchemeHttps &&
            (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
             uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase));

        private static void Check(string url, string what)
        {
            if (!Allowed(url)) throw new HttpRequestException($"refused, not GitHub: {url}");
            Diagnostics.DevLog.Note("update", $"{what} {url}");
        }

        public override Task DownloadFile(string url, string targetFile, Action<int> progress, IDictionary<string, string>? headers, double timeout, CancellationToken cancelToken = default)
        {
            Check(url, "downloading");
            return base.DownloadFile(url, targetFile, progress, headers, timeout, cancelToken);
        }

        public override Task<byte[]> DownloadBytes(string url, IDictionary<string, string>? headers, double timeout)
        {
            Check(url, "reading");
            return base.DownloadBytes(url, headers, timeout);
        }

        public override Task<string> DownloadString(string url, IDictionary<string, string>? headers, double timeout)
        {
            Check(url, "asking");
            return base.DownloadString(url, headers, timeout);
        }

        /// <summary>The tool's own User-Agent, as every other request it makes.</summary>
        protected override HttpClient CreateHttpClient(IDictionary<string, string>? headers, double timeout)
        {
            var http = new HttpClient(CreateHttpClientHandler()) { Timeout = TimeSpan.FromMinutes(timeout) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd(Branding.UserAgent);
            foreach (var (name, value) in headers ?? new Dictionary<string, string>())
                http.DefaultRequestHeaders.Add(name, value);
            return http;
        }
    }

    /// <summary>What Velopack says, from Information up, into the dev log under "velo".</summary>
    private sealed class ToDevLog : IVelopackLogger
    {
        public void Log(VelopackLogLevel logLevel, string? message, Exception? exception)
        {
            if (logLevel < VelopackLogLevel.Information) return;
            Diagnostics.DevLog.Note("velo", message + (exception is null ? "" : $" [{exception.GetType().Name}: {exception.Message}]"));
        }
    }
}
