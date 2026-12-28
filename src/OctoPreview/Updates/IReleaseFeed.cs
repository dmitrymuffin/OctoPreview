using System;
using System.Threading;
using System.Threading.Tasks;

namespace OctoPreview.Updates;

/// <summary>A newer release that a look at the feed found.</summary>
/// <param name="Version">Its version.</param>
/// <param name="Page">Its page on GitHub, for a copy that cannot install it itself.</param>
/// <param name="Payload">What the feed needs to download it again; null for a feed that cannot.</param>
public sealed record Found(ReleaseVersion Version, string Page, object? Payload = null);

/// <summary>
/// Where newer releases are looked for. Two of them, and both ask GitHub and
/// nothing else: <see cref="GitHubReleases"/> for a copy run from a zip, which
/// can only say there is one and show its page, and <see cref="InstalledUpdates"/>
/// for a copy the installer put in, which can download it and restart into it.
/// </summary>
public interface IReleaseFeed
{
    /// <summary>True when this copy can download a release and restart into it; false when all it can do is open the page.</summary>
    bool CanInstall { get; }

    /// <summary>The newest release newer than <paramref name="current"/>, or null when there is none. Throws when the feed could not be read.</summary>
    Task<Found?> Newer(ReleaseVersion current, CancellationToken cancel);

    /// <summary>Downloads it, saying how far (0-100). Only when <see cref="CanInstall"/>.</summary>
    Task Download(Found found, Action<int> progress, CancellationToken cancel);

    /// <summary>
    /// Starts the installer's updater, which waits for this process to leave,
    /// puts the downloaded release in place and - when <paramref name="restart"/> -
    /// starts it. The caller then closes the program the ordinary way. Only when
    /// <see cref="CanInstall"/>. No restart is the update the player asked for on
    /// the way out: the program was closing anyway.
    /// </summary>
    void ApplyOnExit(Found found, bool restart);
}
